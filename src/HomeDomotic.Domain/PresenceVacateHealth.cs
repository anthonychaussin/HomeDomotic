using System.Text.Json;

namespace HomeDomotic.Domain;

/// <summary>Diagnostic santé : pièces à lumières dont l’extinction présence est impossible ou absente.</summary>
public static class PresenceVacateHealth
{
    public const int MuteHours = 12;

    public sealed record Issue(string Code, string RoomId, string RoomName, string Detail, string Severity = "warn");

    public static IReadOnlyList<Issue> Analyze(
        IReadOnlyList<(Guid Id, string Name)> rooms,
        IReadOnlyList<(string RoomId, string Role, string DeviceId)> assignments,
        IReadOnlyDictionary<string, Device> devices,
        IReadOnlySet<string> vacateSensorIds,
        DateTimeOffset now)
    {
        var issues = new List<Issue>();
        foreach (var room in rooms)
        {
            var rid = room.Id.ToString();
            var asgs = assignments.Where(a => a.RoomId == rid).ToList();
            var lightIds = asgs.Where(a => a.Role == "light").Select(a => a.DeviceId).ToList();
            if (lightIds.Count == 0) continue;

            var sensorIds = asgs.Where(a => a.Role == "sensor").Select(a => a.DeviceId).ToList();
            var presenceCapable = new List<string>();
            var nonPresenceSensors = new List<string>();
            foreach (var sid in sensorIds)
            {
                if (!devices.TryGetValue(sid, out var dev))
                {
                    issues.Add(new("sensor_missing", rid, room.Name, $"Capteur {sid} introuvable."));
                    continue;
                }
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(dev.State) ? "{}" : dev.State);
                if (TryOccupied(doc.RootElement, out _))
                    presenceCapable.Add(sid);
                else
                    nonPresenceSensors.Add(dev.Name);
            }

            if (presenceCapable.Count == 0)
            {
                issues.Add(new("no_presence_sensor", rid, room.Name,
                    "Pièce avec lumière(s) mais aucun capteur presence/occupancy — extinction auto impossible."));
                continue;
            }

            if (!presenceCapable.Any(vacateSensorIds.Contains))
            {
                var names = string.Join(", ", presenceCapable.Select(id => devices.TryGetValue(id, out var d) ? d.Name : id));
                issues.Add(new("not_in_vacate_automation", rid, room.Name,
                    $"Capteur(s) présence ({names}) hors de « Présence – éteindre si vide »."));
            }

            foreach (var sid in presenceCapable)
            {
                var dev = devices[sid];
                if (dev.Availability == "offline")
                {
                    issues.Add(new("presence_offline", rid, room.Name,
                        $"Capteur présence « {dev.Name} » hors ligne."));
                    continue;
                }
                if (dev.UpdatedAt < now.AddHours(-MuteHours))
                {
                    issues.Add(new("presence_mute", rid, room.Name,
                        $"Capteur présence « {dev.Name} » sans mise à jour depuis >{MuteHours} h."));
                }
            }

            // Lumières ON alors que présence live = false (signal, pas preuve de bug).
            var anyOccupied = false;
            foreach (var sid in presenceCapable)
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(devices[sid].State) ? "{}" : devices[sid].State);
                if (TryOccupied(doc.RootElement, out var occ) && occ) anyOccupied = true;
            }
            if (!anyOccupied)
            {
                foreach (var lid in lightIds)
                {
                    if (!devices.TryGetValue(lid, out var light)) continue;
                    using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(light.State) ? "{}" : light.State);
                    var st = doc.RootElement.TryGetProperty("state", out var s) ? s.GetString() : null;
                    if (st is "ON" or "on" or "TRUE")
                    {
                        issues.Add(new("light_on_while_empty", rid, room.Name,
                            $"« {light.Name} » allumée alors que la pièce est vide (live)."));
                    }
                }
            }

            if (nonPresenceSensors.Count > 0)
            {
                // Info : plus bloquant depuis RoomIsClearForAsync, mais mieux en role≠sensor.
                issues.Add(new("non_presence_sensor_role", rid, room.Name,
                    $"En role=sensor sans présence : {string.Join(", ", nonPresenceSensors)} (ignorés pour l’extinction).",
                    "info"));
            }
        }
        return issues;
    }

    /// <summary>Extrait les deviceId des triggers de l’automation « éteindre si vide » (ou équivalent).</summary>
    public static HashSet<string> VacateSensorIdsFromAutomations(IEnumerable<JsonElement> automationData)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var data in automationData)
        {
            if (!data.TryGetProperty("enabled", out var en) || en.ValueKind == JsonValueKind.False) continue;
            if (!data.TryGetProperty("name", out var nameEl)) continue;
            var name = nameEl.GetString() ?? "";
            if (!name.Contains("éteindre", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("eteindre", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("vacate", StringComparison.OrdinalIgnoreCase))
                continue;
            void AddTrigger(JsonElement t)
            {
                if (t.TryGetProperty("deviceId", out var id) && id.GetString() is { } s && s.Length > 0)
                    ids.Add(s);
            }
            if (data.TryGetProperty("triggers", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var t in arr.EnumerateArray()) AddTrigger(t);
            }
            else if (data.TryGetProperty("trigger", out var one)) AddTrigger(one);
        }
        return ids;
    }

    private static bool TryOccupied(JsonElement state, out bool occupied)
    {
        if (state.TryGetProperty("occupancy", out var occupancy) &&
            occupancy.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            occupied = occupancy.GetBoolean();
            return true;
        }
        if (state.TryGetProperty("presence", out var presence) &&
            presence.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            occupied = presence.GetBoolean();
            return true;
        }
        occupied = false;
        return false;
    }
}
