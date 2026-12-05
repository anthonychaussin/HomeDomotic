using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HomeDomotic.Application;

public sealed class LightingLearningService(IDeviceStore devices, IConfigStore configs)
{
    public async Task RefreshAsync()
    {
        var settings = (await configs.ListAsync("settings")).FirstOrDefault();
        var zoneId = settings?.Data.TryGetProperty("timeZone", out var tz) == true ? tz.GetString() : "Europe/Berlin";
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId ?? "Europe/Berlin");
        var assignments = await configs.ListAsync("assignment");
        var rooms = assignments.GroupBy(x => x.Data.GetProperty("deviceId").GetString()!)
            .ToDictionary(g => g.Key, g => g.First().Data.GetProperty("roomId").GetString()!);
        var lights = assignments.Where(x => x.Data.GetProperty("role").GetString() == "light")
            .Select(x => x.Data.GetProperty("deviceId").GetString()!).ToHashSet();
        var names = (await devices.GetDevicesAsync()).ToDictionary(x => x.Id, x => x.Name);
        var observations = await devices.GetLearningObservationsAsync(DateTimeOffset.UtcNow.AddDays(-14));
        var decisions = (await configs.ListAsync("learning_decision"))
            .Select(x => x.Data.GetProperty("key").GetString()).ToHashSet();
        var suggestions = new List<object>();
        foreach (var pattern in LightingPatternDetector.Detect(observations, rooms, lights, zone, DateTimeOffset.UtcNow))
        {
            if (!names.ContainsKey(pattern.DeviceId)) continue;
            var slot = pattern.Time.Hour * 2 + pattern.Time.Minute / 30;
            var key = $"{pattern.DeviceId}|{pattern.State}|{slot}|{pattern.PresenceSensorId ?? "clock"}";
            var id = StableId("suggestion:" + key);
            if (decisions.Contains(id.ToString())) continue;
            var scenario = Scenario(pattern, names[pattern.DeviceId]);
            ConfigValidator.Validate("automation", JsonSerializer.SerializeToElement(scenario));
            suggestions.Add(new
            {
                id, decisionId = StableId("decision:" + key), automationId = StableId("automation:" + key),
                title = $"{(pattern.State == "ON" ? "Allumer" : "Éteindre")} {names[pattern.DeviceId]}",
                deviceId = pattern.DeviceId, state = pattern.State,
                occurrences = pattern.Occurrences, distinctDays = pattern.DistinctDays,
                confidence = pattern.DistinctDays >= 5 ? "élevée" : "modérée",
                suggestedTime = pattern.Time.ToString("HH:mm"),
                presenceSensorId = pattern.PresenceSensorId,
                warning = "Une indisponibilité Zigbee peut être une perte radio. Si l'interrupteur coupe l'alimentation, l'allumage MQTT peut échouer tant que l'ampoule est hors tension.",
                scenario
            });
        }
        await configs.SetFactAsync("learning:suggestions", JsonSerializer.SerializeToElement(new { suggestions }));
    }

    private static Guid StableId(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new Guid(bytes.AsSpan(0, 16));
    }

    private static object Scenario(LightingPattern pattern, string name)
    {
        object trigger;
        object conditions;
        if (pattern.PresenceSensorId is { } sensor)
        {
            trigger = new { kind = "device.changed", deviceId = sensor, property = "occupancy", @operator = "eq", value = true };
            var minute = pattern.Time.Hour * 60 + pattern.Time.Minute;
            var start = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes((minute + 1410) % 1440)).ToString("HH:mm");
            var end = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes((minute + 30) % 1440)).ToString("HH:mm");
            var items = new List<object> { new { kind = "time.window", start, end } };
            if (pattern.LowLight)
                items.Add(new { kind = "device.value", deviceId = sensor, property = "illuminance", @operator = "lt", value = 30 });
            conditions = new { all = items };
        }
        else
        {
            trigger = new { kind = "clock.at", time = pattern.Time.ToString("HH:mm"), profile = "all" };
            conditions = new { all = Array.Empty<object>() };
        }
        return new
        {
            schemaVersion = 1, name = $"Habitude : {(pattern.State == "ON" ? "allumer" : "éteindre")} {name}",
            enabled = true, trigger, conditions,
            actions = new[] { new { kind = "device.set", deviceId = pattern.DeviceId,
                property = "state", value = pattern.State } }
        };
    }
}
