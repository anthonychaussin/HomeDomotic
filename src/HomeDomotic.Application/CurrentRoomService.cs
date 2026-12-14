using System.Text.Json;
using HomeDomotic.Domain;

namespace HomeDomotic.Application;

/// <summary>
/// Orchestration « pièce courante » : persistance, lumières, anti-rebond extinction.
/// Remplace Présence–pièce active / éteindre si vide pour l’éclairage.
/// </summary>
public sealed class CurrentRoomService(
    IConfigStore config,
    IDeviceStore store,
    CommandService commands)
{
    public const string FactKey = "current-room";
    private static readonly TimeSpan OffDebounce = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DoorRecent = TimeSpan.FromSeconds(60);
    /// <summary>Après un allumage manuel / physique, aucune règle auto ne doit rééteindre.</summary>
    private static readonly TimeSpan ManualOnGrace = TimeSpan.FromMinutes(30);
    private static readonly HashSet<string> ManualOnSources = new(StringComparer.OrdinalIgnoreCase)
    {
        "manual", "android", "device", "physical"
    };
    private static readonly TimeZoneInfo Berlin =
        TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "W. Europe Standard Time" : "Europe/Berlin");

    private readonly object gate = new();
    private CurrentRoomTracker? tracker;
    private CancellationTokenSource? pendingOff;
    private string? pendingOffRoomId;

    public async Task<CurrentRoomTracker.Snapshot> GetSnapshotAsync()
    {
        await EnsureTrackerAsync();
        lock (gate) return tracker!.State;
    }

    public async Task<string> DescribeAsync()
    {
        await EnsureTrackerAsync();
        lock (gate) return tracker!.Describe(Berlin);
    }

    public const string VacationPauseFactKey = "vacation-pause";

    public async Task HandleEventAsync(AutomationEvent e)
    {
        await EnsureTrackerAsync();
        if (await IsVacationPausedAsync()) return;

        if (e.Kind is "network.leave" or "network.quiet_departure")
        {
            if (!IsPhoneNetwork(e)) return;
            CurrentRoomTracker.Transition t;
            lock (gate) t = tracker!.OnAway(e.At);
            await PersistAsync(t);
            // Une seule extinction à l’entrée en absent — sinon chaque poll réseau
            // (quiet_departure) ré-éteint les lumières et empêche tout allumage manuel.
            if (!t.Before.Away && t.After.Away)
                await TurnAllLightsOffAsync("absent");
            return;
        }

        if (e.Kind == "network.enter")
        {
            if (!IsPhoneNetwork(e)) return;
            CurrentRoomTracker.Transition t;
            lock (gate) t = tracker!.OnHome(e.At);
            await PersistAsync(t);
            return;
        }

        if (e.Kind != "device.changed") return;
        if (!e.Payload.TryGetProperty("deviceId", out var idEl) || idEl.GetString() is not { } deviceId) return;
        if (!e.Payload.TryGetProperty("previous", out var previous) || !e.Payload.TryGetProperty("current", out var current))
            return;

        if (ContactBecameOpen(previous, current))
        {
            await config.SetFactAsync("arrival-door-open-at",
                JsonSerializer.SerializeToElement(new { at = e.At, deviceId }));
            return;
        }

        if (!PresenceBecameTrue(previous, current)) return;

        var map = await SensorRoomMapAsync();
        if (!map.TryGetValue(deviceId, out var binding)) return;

        var doorRecent = await DoorRecentlyOpenAsync(e.At);
        var prevOccupied = await RoomPresenceLiveAsync(tracker!.State.RoomId);

        CurrentRoomTracker.Transition transition;
        lock (gate)
        {
            transition = tracker!.OnPresenceRising(
                new CurrentRoomTracker.Detection(deviceId, binding.SensorName, binding.RoomId, binding.RoomName, e.At),
                doorRecent,
                prevOccupied);
        }

        await PersistAsync(transition);
        await config.LogDecisionAsync("current-room", binding.RoomId,
            transition.RoomChanged ? "switch" : "keep",
            transition.Reason,
            new
            {
                room = transition.After.RoomName,
                sensor = transition.After.SensorName,
                night = transition.After.NightHold,
                away = transition.After.Away
            });

        if (transition.After.NightHold || transition.After.Away) return;
        if (transition.RoomChanged)
            await ApplyRoomSwitchAsync(transition.Before.RoomId, transition.After.RoomId!);
        else if (transition.After.RoomId is not null)
            await EnsureRoomLightsOnAsync(transition.After.RoomId);
    }

    public async Task BeginNightHoldAsync(string roomId, DateTimeOffset at)
    {
        await EnsureTrackerAsync();
        var name = await RoomNameAsync(roomId) ?? roomId;
        CurrentRoomTracker.Transition t;
        lock (gate) t = tracker!.BeginNightHold(roomId, name, at);
        await PersistAsync(t);
        CancelPendingOff();
        await config.LogDecisionAsync("current-room", roomId, "night", t.Reason, null);
    }

    public async Task EndNightHoldAsync(DateTimeOffset at)
    {
        await EnsureTrackerAsync();
        CurrentRoomTracker.Transition t;
        lock (gate) t = tracker!.EndNightHold(at);
        await PersistAsync(t);
        await config.LogDecisionAsync("current-room", t.After.RoomId ?? "", "morning", t.Reason, null);
    }

    private async Task ApplyRoomSwitchAsync(string? previousRoomId, string newRoomId)
    {
        CancelPendingOff();
        await EnsureRoomLightsOnAsync(newRoomId);
        if (previousRoomId is null || previousRoomId == newRoomId) return;
        if (await IsOutdoorAsync(previousRoomId)) return;

        pendingOffRoomId = previousRoomId;
        pendingOff = new CancellationTokenSource();
        var token = pendingOff.Token;
        var leaveRoom = previousRoomId;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(OffDebounce, token);
                // Toujours éteindre l’ancienne pièce si on n’y est plus.
                string? current;
                lock (gate) current = tracker?.State.RoomId;
                if (token.IsCancellationRequested) return;
                if (string.Equals(current, leaveRoom, StringComparison.Ordinal)) return;
                await TurnRoomLightsOffAsync(leaveRoom, "relais — autre pièce");
            }
            catch (OperationCanceledException) { }
        }, token);
    }

    private void CancelPendingOff()
    {
        try { pendingOff?.Cancel(); } catch { /* ignore */ }
        pendingOff?.Dispose();
        pendingOff = null;
        pendingOffRoomId = null;
    }

    private async Task EnsureRoomLightsOnAsync(string roomId)
    {
        if (await IsOutdoorAsync(roomId)) return;
        if (!await ShouldLightRoomAsync(roomId)) return;
        foreach (var lightId in await LightsInRoomAsync(roomId))
        {
            if (await IsFadeActiveAsync(lightId)) continue;
            await commands.ExecuteAsync(new(lightId, "state", JsonSerializer.SerializeToElement("ON")), "current-room");
        }
        await config.LogDecisionAsync("current-room.lights", roomId, "on",
            "Allumage pièce courante.", null);
    }

    private async Task TurnRoomLightsOffAsync(string roomId, string reason)
    {
        foreach (var lightId in await LightsInRoomAsync(roomId))
        {
            if (await HasRecentManualOnAsync(lightId))
            {
                await config.LogDecisionAsync("current-room.lights", lightId, "skip",
                    "Allumage manuel/physique récent — pas d’extinction auto.", new { reason });
                continue;
            }
            await commands.ExecuteAsync(new(lightId, "state", JsonSerializer.SerializeToElement("OFF")), "current-room");
        }
        await config.LogDecisionAsync("current-room.lights", roomId, "off", reason, null);
    }

    private async Task TurnAllLightsOffAsync(string reason)
    {
        CancelPendingOff();
        foreach (var item in await config.ListAsync("assignment"))
        {
            if (!item.Data.GetProperty("role").ValueEquals("light")) continue;
            var id = item.Data.GetProperty("deviceId").GetString()!;
            if (await HasRecentManualOnAsync(id))
            {
                await config.LogDecisionAsync("current-room.lights", id, "skip",
                    "Allumage manuel/physique récent — pas d’extinction auto.", new { reason });
                continue;
            }
            await commands.ExecuteAsync(new(id, "state", JsonSerializer.SerializeToElement("OFF")), "current-room");
        }
        await config.LogDecisionAsync("current-room.lights", "home", "off", reason, null);
    }

    private async Task<bool> HasRecentManualOnAsync(string lightId)
    {
        var intent = await config.GetFactAsync("local:power-intent:" + lightId);
        if (intent is null) return false;
        if (!intent.Value.TryGetProperty("source", out var src) ||
            src.GetString() is not { } source ||
            !ManualOnSources.Contains(source))
            return false;
        if (!intent.Value.TryGetProperty("payload", out var payload) ||
            !payload.TryGetProperty("state", out var state) ||
            !state.ValueEquals("ON"))
            return false;
        if (!intent.Value.TryGetProperty("issued", out var issuedEl) ||
            !issuedEl.TryGetDateTimeOffset(out var issued))
            return false;
        return DateTimeOffset.UtcNow - issued <= ManualOnGrace;
    }

    private async Task<bool> ShouldLightRoomAsync(string roomId)
    {
        // Chambre : volet fermé (≤ 20 %) comme avant, sinon on n’allume pas le jour.
        var name = await RoomNameAsync(roomId) ?? "";
        if (name.Contains("Chambre", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var item in await config.ListAsync("assignment"))
            {
                if (!item.Data.GetProperty("roomId").ValueEquals(roomId)) continue;
                if (!item.Data.GetProperty("role").ValueEquals("shutter")) continue;
                var shutterId = item.Data.GetProperty("deviceId").GetString()!;
                var devices = await store.GetDevicesAsync();
                var shutter = devices.FirstOrDefault(d => d.Id == shutterId);
                if (shutter is null) continue;
                using var doc = JsonDocument.Parse(shutter.State);
                if (doc.RootElement.TryGetProperty("position", out var pos) &&
                    pos.TryGetInt32(out var openPct) && openPct > 20)
                    return false;
            }
        }
        return true;
    }

    private async Task<bool> IsVacationPausedAsync()
    {
        var fact = await config.GetFactAsync(VacationPauseFactKey);
        if (fact is null) return false;
        if (fact.Value.ValueKind == JsonValueKind.True) return true;
        if (fact.Value.ValueKind == JsonValueKind.Object &&
            fact.Value.TryGetProperty("active", out var active) &&
            active.ValueKind == JsonValueKind.True)
            return true;
        return false;
    }

    private async Task EnsureTrackerAsync()
    {
        if (tracker is not null) return;
        var roomItems = await config.ListAsync("room");
        var defs = new List<CurrentRoomTracker.RoomDef>();
        string? entranceId = null, bathId = null;
        foreach (var r in roomItems)
        {
            var name = r.Data.TryGetProperty("name", out var n) ? n.GetString() ?? r.Id.ToString() : r.Id.ToString();
            var id = r.Id.ToString();
            var isEntrance = name.Contains("Entrée", StringComparison.OrdinalIgnoreCase) ||
                             name.Contains("Entree", StringComparison.OrdinalIgnoreCase);
            var isBath = name.Contains("bain", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("SDB", StringComparison.OrdinalIgnoreCase);
            var isOutdoor = name.Contains("Terrasse", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Balcon", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Jardin", StringComparison.OrdinalIgnoreCase);
            if (isEntrance) entranceId = id;
            if (isBath) bathId = id;
            defs.Add(new(id, name, isEntrance, isBath, isOutdoor));
        }

        var bleed = new List<string>();
        if (entranceId is not null && bathId is not null)
            bleed.Add(CurrentRoomTracker.BleedKey(entranceId, bathId));

        var created = new CurrentRoomTracker(defs, bleed);
        var fact = await config.GetFactAsync(FactKey);
        if (fact is not null)
        {
            try
            {
                var snap = JsonSerializer.Deserialize<CurrentRoomTracker.Snapshot>(fact.Value.GetRawText(),
                    JsonSerializerOptions.Web);
                if (snap is not null) created.Restore(snap);
            }
            catch { /* fresh */ }
        }
        lock (gate) tracker ??= created;
    }

    private async Task PersistAsync(CurrentRoomTracker.Transition transition)
    {
        await config.SetFactAsync(FactKey, JsonSerializer.SerializeToElement(transition.After, JsonSerializerOptions.Web));
    }

    private async Task<Dictionary<string, (string RoomId, string RoomName, string SensorName)>> SensorRoomMapAsync()
    {
        var rooms = (await config.ListAsync("room")).ToDictionary(
            r => r.Id.ToString(),
            r => r.Data.TryGetProperty("name", out var n) ? n.GetString() ?? r.Id.ToString() : r.Id.ToString(),
            StringComparer.Ordinal);
        var devices = (await store.GetDevicesAsync()).ToDictionary(d => d.Id, StringComparer.Ordinal);
        var map = new Dictionary<string, (string, string, string)>(StringComparer.Ordinal);
        foreach (var a in await config.ListAsync("assignment"))
        {
            if (!a.Data.GetProperty("role").ValueEquals("sensor")) continue;
            var deviceId = a.Data.GetProperty("deviceId").GetString()!;
            var roomId = a.Data.GetProperty("roomId").GetString()!;
            if (!rooms.TryGetValue(roomId, out var roomName)) continue;
            if (!devices.TryGetValue(deviceId, out var dev)) continue;
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(dev.State) ? "{}" : dev.State);
            if (!doc.RootElement.TryGetProperty("presence", out _) &&
                !doc.RootElement.TryGetProperty("occupancy", out _)) continue;
            map[deviceId] = (roomId, roomName, dev.Name);
        }
        return map;
    }

    private async Task<IReadOnlyList<string>> LightsInRoomAsync(string roomId)
    {
        return (await config.ListAsync("assignment"))
            .Where(a => a.Data.GetProperty("role").ValueEquals("light") &&
                        a.Data.GetProperty("roomId").ValueEquals(roomId))
            .Select(a => a.Data.GetProperty("deviceId").GetString()!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private async Task<string?> RoomNameAsync(string roomId)
    {
        foreach (var r in await config.ListAsync("room"))
            if (r.Id.ToString() == roomId)
                return r.Data.TryGetProperty("name", out var n) ? n.GetString() : roomId;
        return null;
    }

    private async Task<bool> IsOutdoorAsync(string roomId)
    {
        var name = await RoomNameAsync(roomId) ?? "";
        return name.Contains("Terrasse", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Balcon", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Jardin", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> RoomPresenceLiveAsync(string? roomId)
    {
        if (roomId is null) return false;
        var map = await SensorRoomMapAsync();
        var devices = await store.GetDevicesAsync();
        foreach (var (sensorId, binding) in map)
        {
            if (binding.RoomId != roomId) continue;
            var dev = devices.FirstOrDefault(d => d.Id == sensorId);
            if (dev is null || dev.Availability != "online") continue;
            using var doc = JsonDocument.Parse(dev.State);
            if (doc.RootElement.TryGetProperty("presence", out var p) && p.ValueKind == JsonValueKind.True) return true;
            if (doc.RootElement.TryGetProperty("occupancy", out var o) && o.ValueKind == JsonValueKind.True) return true;
        }
        return false;
    }

    private async Task<bool> DoorRecentlyOpenAsync(DateTimeOffset now)
    {
        var fact = await config.GetFactAsync("arrival-door-open-at");
        if (fact is null || !fact.Value.TryGetProperty("at", out var atEl)) return false;
        if (!atEl.TryGetDateTimeOffset(out var at)) return false;
        return now - at <= DoorRecent;
    }

    private async Task<bool> IsFadeActiveAsync(string lightId)
    {
        var fade = await config.GetFactAsync("fade-off:" + lightId);
        return fade is not null &&
               fade.Value.TryGetProperty("until", out var u) &&
               u.TryGetDateTimeOffset(out var until) &&
               until > DateTimeOffset.UtcNow;
    }

    private static bool PresenceBecameTrue(JsonElement previous, JsonElement current)
    {
        foreach (var prop in new[] { "presence", "occupancy" })
        {
            if (!current.TryGetProperty(prop, out var now) || !previous.TryGetProperty(prop, out var before)) continue;
            if (now.ValueKind == JsonValueKind.True && before.ValueKind != JsonValueKind.True) return true;
        }
        return false;
    }

    private static bool ContactBecameOpen(JsonElement previous, JsonElement current)
    {
        if (!current.TryGetProperty("contact", out var now) || !previous.TryGetProperty("contact", out var before))
            return false;
        return before.ValueKind == JsonValueKind.True && now.ValueKind == JsonValueKind.False;
    }

    private bool IsPhoneNetwork(AutomationEvent e)
    {
        // Tous les network.* du foyer comptent comme présence humaine pour l’extinction totale.
        // S’il y a plusieurs téléphones, on n’éteint que si on traite quiet_departure / leave
        // (le NetworkWorker ne les publie qu’après absence prolongée).
        return e.Payload.TryGetProperty("networkDeviceId", out _);
    }
}
