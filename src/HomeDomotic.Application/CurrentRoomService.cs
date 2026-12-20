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
    CommandService commands,
    IAutomationEventBus events)
{
    public const string FactKey = "current-room";
    /// <summary>Temps laissé à quelqu’un qui ne fait que passer pour être vu dans une autre pièce.</summary>
    private static readonly TimeSpan BleedConfirm = TimeSpan.FromSeconds(3);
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

    /// <summary>Au-delà, un capteur probablement bloqué à « occupé » : on laisse la lumière.</summary>
    private static readonly TimeSpan VacateMaxWait = TimeSpan.FromHours(6);
    public const string EntryDoorFactKey = "entry-door-open-at";
    public const string InteriorPresenceFactKey = "interior-presence-at";
    public const string InteriorClearedFactKey = "interior-cleared-at";
    public const string InteriorMotionFactKey = "interior-motion-at";
    public const string AwayFactKey = "home-away-at";

    private readonly object gate = new();
    private CurrentRoomTracker? tracker;
    private readonly Dictionary<string, CancellationTokenSource> pendingOffs = new(StringComparer.Ordinal);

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

        if (e.Kind == "clock.at") { await CheckDepartureAsync(e.At); return; }

        if (e.Kind != "device.changed") return;
        if (!e.Payload.TryGetProperty("deviceId", out var idEl) || idEl.GetString() is not { } deviceId) return;
        if (!e.Payload.TryGetProperty("previous", out var previous) || !e.Payload.TryGetProperty("current", out var current))
            return;

        if (ContactBecameOpen(previous, current))
        {
            await config.SetFactAsync("arrival-door-open-at",
                JsonSerializer.SerializeToElement(new { at = e.At, deviceId }));
            if (await IsEntryDoorAsync(deviceId))
            {
                await config.SetFactAsync(EntryDoorFactKey,
                    JsonSerializer.SerializeToElement(new { at = e.At, deviceId }));
                // Maison vide + porte d’entrée qui s’ouvre = quelqu’un rentre (pas besoin du téléphone).
                bool away;
                lock (gate) away = tracker!.State.Away;
                if (HomeArrivalRule.DoorOpeningIsArrival(away))
                {
                    await config.SetFactAsync(HomeArrivalRule.FactKey,
                        JsonSerializer.SerializeToElement(new { at = e.At, deviceId }));
                    await config.LogDecisionAsync("current-room", "home", "arrival",
                        "Porte d’entrée ouverte alors que la maison était vide — retour.", new { deviceId });
                    events.Publish(HomeArrivalRule.EventKind, new { deviceId, at = e.At }, $"arrival:{e.At.UtcTicks}");
                }
            }
            return;
        }

        await EndNightOnWakeUpAsync(e.At, deviceId, previous, current);

        var rising = BecameTrue(previous, current, "presence") || BecameTrue(previous, current, "occupancy");
        var cleared = BecameTrue(current, previous, "presence") || BecameTrue(current, previous, "occupancy");
        if (!rising && !cleared) return;

        var map = await SensorRoomMapAsync();
        if (!map.TryGetValue(deviceId, out var binding)) return;

        if (!await IsOutdoorAsync(binding.RoomId))
        {
            var seen = JsonSerializer.SerializeToElement(new { at = e.At, deviceId, roomId = binding.RoomId });
            await config.SetFactAsync(rising ? InteriorPresenceFactKey : InteriorClearedFactKey, seen);
            if (rising && BecameTrue(previous, current, "occupancy")) await config.SetFactAsync(InteriorMotionFactKey, seen);
        }
        if (!rising) return;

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
        if (transition.Bleed)
            ConfirmBleedLater(new(deviceId, binding.SensorName, binding.RoomId, binding.RoomName, e.At), transition.After.RoomId);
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

    public async Task EndNightHoldAsync(DateTimeOffset at, string reason = "fin tenue nuit (Matin)")
    {
        await EnsureTrackerAsync();
        CurrentRoomTracker.Transition t;
        lock (gate) t = tracker!.EndNightHold(at, reason);
        await PersistAsync(t);
        await config.LogDecisionAsync("current-room", t.After.RoomId ?? "", "morning", t.Reason, null);
    }

    /// <summary>L’occupant s’est levé : la présence reprend la main sans attendre le scénario « Matin ».</summary>
    private async Task EndNightOnWakeUpAsync(DateTimeOffset at, string deviceId, JsonElement previous, JsonElement current)
    {
        CurrentRoomTracker.Snapshot night;
        lock (gate) night = tracker!.State;
        if (!night.NightHold) return;
        var shutter = WakeUpRule.ShutterOpened(previous, current);
        if (!shutter && !BecameTrue(previous, current, "occupancy")) return;

        var settings = WakeUpSettings.Parse((await config.ListAsync("settings")).FirstOrDefault()?.Data);
        var local = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Berlin).DateTime);
        if (!WakeUpRule.CanEnd(night, at, local, settings)) return;
        foreach (var a in await config.ListAsync("assignment"))
        {
            if (!a.Data.GetProperty("deviceId").ValueEquals(deviceId)) continue;
            var roomId = a.Data.GetProperty("roomId").GetString()!;
            var proof = shutter
                ? a.Data.GetProperty("role").ValueEquals("shutter")
                : a.Data.GetProperty("role").ValueEquals("sensor") && roomId != night.NightRoomId;
            if (!proof || await IsOutdoorAsync(roomId)) continue;
            await EndNightHoldAsync(at, shutter ? "réveil — volet ouvert" : "réveil — mouvement hors de la chambre");
            return;
        }
    }

    private void ConfirmBleedLater(CurrentRoomTracker.Detection detection, string? roomAtDetection) =>
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(BleedConfirm);
                if (await IsVacationPausedAsync() || !await RoomPresenceLiveAsync(detection.RoomId)) return;
                CurrentRoomTracker.Transition? t;
                lock (gate) t = tracker!.ConfirmBleed(detection, roomAtDetection, DateTimeOffset.UtcNow);
                if (t is null) return;
                await PersistAsync(t);
                await config.LogDecisionAsync("current-room", detection.RoomId, t.RoomChanged ? "switch" : "light", t.Reason,
                    new { room = detection.RoomName, sensor = detection.SensorName });
                if (t.RoomChanged) await ApplyRoomSwitchAsync(t.Before.RoomId, detection.RoomId);
                else
                {
                    CancelPendingOff(detection.RoomId);
                    await EnsureRoomLightsOnAsync(detection.RoomId);
                    ScheduleVacate(detection.RoomId);
                }
            }
            catch (Exception ex)
            {
                await config.LogDecisionAsync("current-room", detection.RoomId, "error", ex.Message, null);
            }
        });

    private async Task ApplyRoomSwitchAsync(string? previousRoomId, string newRoomId)
    {
        CancelPendingOff(newRoomId);
        await EnsureRoomLightsOnAsync(newRoomId);
        if (previousRoomId is null || previousRoomId == newRoomId) return;
        if (await IsOutdoorAsync(previousRoomId)) return;
        ScheduleVacate(previousRoomId);
    }

    private void ScheduleVacate(string leaveRoom)
    {
        var cts = new CancellationTokenSource();
        lock (gate)
        {
            if (pendingOffs.Remove(leaveRoom, out var old)) { try { old.Cancel(); } catch { /* ignore */ } }
            pendingOffs[leaveRoom] = cts;
        }
        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(OffDebounce, token);
                // N’éteindre l’ancienne pièce que lorsque TOUS ses capteurs de présence
                // la voient vide (un faux déclenchement ailleurs ne suffit plus).
                DateTimeOffset? clearSince = null;
                var waitingLogged = false;
                var started = DateTimeOffset.UtcNow;
                while (!token.IsCancellationRequested && DateTimeOffset.UtcNow - started < VacateMaxWait)
                {
                    string? current;
                    bool suspended;
                    lock (gate)
                    {
                        current = tracker?.State.RoomId;
                        suspended = tracker?.State.Away == true || tracker?.State.NightHold == true;
                    }
                    if (suspended) return;
                    var live = await RoomPresenceLiveAsync(leaveRoom);
                    var verdict = RoomVacateRule.Decide(
                        string.Equals(current, leaveRoom, StringComparison.Ordinal), live, clearSince, DateTimeOffset.UtcNow);
                    if (verdict.Action == RoomVacateRule.Action.Abort) return;
                    if (verdict.Action == RoomVacateRule.Action.TurnOff)
                    {
                        if (token.IsCancellationRequested) return;
                        await TurnRoomLightsOffAsync(leaveRoom, "relais — pièce quittée et vide");
                        return;
                    }
                    if (live && !waitingLogged)
                    {
                        waitingLogged = true;
                        await config.LogDecisionAsync("current-room.lights", leaveRoom, "hold",
                            "Pièce quittée mais capteur encore occupé — lumière conservée.", null);
                    }
                    clearSince = verdict.ClearSince;
                    await Task.Delay(RoomVacateRule.PollInterval, token);
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                lock (gate)
                {
                    if (pendingOffs.TryGetValue(leaveRoom, out var mine) && ReferenceEquals(mine, cts))
                        pendingOffs.Remove(leaveRoom);
                }
                cts.Dispose();
            }
        }, CancellationToken.None);
    }

    /// <summary>Annule l’extinction différée d’une pièce, ou de toutes si <paramref name="roomId"/> est null.</summary>
    private void CancelPendingOff(string? roomId = null)
    {
        lock (gate)
        {
            var keys = roomId is null ? pendingOffs.Keys.ToList() : [roomId];
            foreach (var key in keys)
            {
                if (!pendingOffs.Remove(key, out var cts)) continue;
                try { cts.Cancel(); } catch { /* ignore */ }
            }
        }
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
        // Chambre : volet ouvert à 20 % au plus, sinon on n’allume pas le jour.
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
                if (CoverSemantics.LetsDaylightIn(doc.RootElement)) return false;
            }
        }
        return true;
    }

    private Task<bool> IsVacationPausedAsync() => VacationPause.IsActiveAsync(config);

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

    private static bool BecameTrue(JsonElement previous, JsonElement current, string property) =>
        current.TryGetProperty(property, out var now) && previous.TryGetProperty(property, out var before) &&
        now.ValueKind == JsonValueKind.True && before.ValueKind != JsonValueKind.True;

    private static bool ContactBecameOpen(JsonElement previous, JsonElement current)
    {
        if (!current.TryGetProperty("contact", out var now) || !previous.TryGetProperty("contact", out var before))
            return false;
        return before.ValueKind == JsonValueKind.True && now.ValueKind == JsonValueKind.False;
    }

    private async Task<DateTimeOffset?> FactTimeAsync(string key)
    {
        var fact = await config.GetFactAsync(key);
        if (fact is null || fact.Value.ValueKind != JsonValueKind.Object ||
            !fact.Value.TryGetProperty("at", out var atEl) ||
            !atEl.TryGetDateTimeOffset(out var at))
            return null;
        return at;
    }

    /// <summary>Contact (porte) rattaché à une pièce « Entrée » — les fenêtres ne comptent pas.</summary>
    private async Task<bool> IsEntryDoorAsync(string deviceId)
    {
        foreach (var a in await config.ListAsync("assignment"))
        {
            if (!a.Data.TryGetProperty("deviceId", out var d) || !d.ValueEquals(deviceId)) continue;
            if (!a.Data.TryGetProperty("roomId", out var r) || r.GetString() is not { } roomId) continue;
            var name = await RoomNameAsync(roomId) ?? "";
            if (name.Contains("Entrée", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Entree", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>Chaque minute : la porte d’entrée et les capteurs disent-ils que la maison est vide ?</summary>
    private async Task CheckDepartureAsync(DateTimeOffset at)
    {
        lock (gate) if (tracker!.State.Away) return;
        var door = await FactTimeAsync(EntryDoorFactKey);
        var awayAt = await FactTimeAsync(AwayFactKey);
        var (available, live) = await InteriorSensorsAsync();
        var verdict = HomeAwayRule.Evaluate(at, new(
            door,
            await FactTimeAsync(InteriorPresenceFactKey),
            await FactTimeAsync(InteriorClearedFactKey),
            await FactTimeAsync(InteriorMotionFactKey),
            awayAt, live, available));
        if (!verdict.Allowed) return;

        CurrentRoomTracker.Transition t;
        lock (gate) t = tracker!.OnAway(at);
        await PersistAsync(t);
        await config.LogDecisionAsync("current-room", "home", "away", verdict.Reason, new { door });
        await TurnAllLightsOffAsync("absent");
        if (awayAt > door) return; // Même sortie : les scénarios de départ ont déjà tourné.
        await config.SetFactAsync(AwayFactKey, JsonSerializer.SerializeToElement(new { at }));
        events.Publish(HomeAwayRule.DepartureEventKind, new { at, door }, $"departure:{door!.Value.UtcTicks}");
    }

    private async Task<(bool Available, bool Live)> InteriorSensorsAsync()
    {
        var devices = (await store.GetDevicesAsync()).ToDictionary(d => d.Id, StringComparer.Ordinal);
        var available = false;
        foreach (var (sensorId, binding) in await SensorRoomMapAsync())
        {
            if (await IsOutdoorAsync(binding.RoomId)) continue;
            if (devices.GetValueOrDefault(sensorId)?.Availability != "online") continue;
            available = true;
            if (await RoomPresenceLiveAsync(binding.RoomId)) return (true, true);
        }
        return (available, false);
    }
}
