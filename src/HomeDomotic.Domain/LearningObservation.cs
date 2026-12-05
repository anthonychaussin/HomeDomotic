namespace HomeDomotic.Domain;

public sealed record LearningObservation(string DeviceId, string Kind, string Value, DateTimeOffset At);

public sealed record LightingPattern(string DeviceId, string State, TimeOnly Time, int Occurrences,
    int DistinctDays, string? PresenceSensorId, bool LowLight);

public static class LightingPatternDetector
{
    public static IReadOnlyList<LightingPattern> Detect(
        IReadOnlyList<LearningObservation> observations,
        IReadOnlyDictionary<string, string> rooms,
        IReadOnlySet<string> lightIds,
        TimeZoneInfo zone,
        DateTimeOffset now)
    {
        var start = now.AddDays(-14);
        var recent = observations.Where(x => x.At >= start && x.At <= now).OrderBy(x => x.At).ToArray();
        var commands = recent.Where(x => x.Kind == "command").ToArray();
        var occupancy = recent.Where(x => (x.Kind is "occupancy" or "presence") && x.Value == "true").ToArray();
        var offline = recent.Where(x => x.Kind == "availability" && x.Value == "offline" && lightIds.Contains(x.DeviceId)).ToArray();
        var lux = recent.Where(x => x.Kind == "illuminance" && double.TryParse(x.Value,
            System.Globalization.CultureInfo.InvariantCulture, out _)).ToArray();
        var lights = recent.Where(x => lightIds.Contains(x.DeviceId) &&
            (x.Kind == "availability" && x.Value == "offline" ||
             x.Kind == "state" && x.Value is "ON" or "OFF"))
            .Where(x => x.Kind != "availability" || offline.Where(o =>
                Math.Abs((o.At - x.At).TotalSeconds) <= 60)
                .Select(o => rooms.GetValueOrDefault(o.DeviceId)).Where(room => room is not null)
                .Distinct().Count() < 3)
            .Select(x => new { Event = x, State = x.Kind == "availability" ? "OFF" : x.Value })
            .Where(x => !commands.Any(c => c.DeviceId == x.Event.DeviceId &&
                Math.Abs((c.At - x.Event.At).TotalMinutes) <= 2))
            .GroupBy(x => (x.Event.DeviceId, x.State))
            .SelectMany(g => g.OrderBy(x => x.Event.At).Where((x, i) => i == 0 ||
                (x.Event.At - g.OrderBy(y => y.Event.At).ElementAt(i - 1).Event.At).TotalSeconds > 60))
            .ToArray();
        var result = new List<LightingPattern>();
        foreach (var group in lights.GroupBy(x => (x.Event.DeviceId, x.State)))
        {
            var room = rooms[group.Key.DeviceId];
            var points = group.Select(x => new { x.Event, Local = TimeZoneInfo.ConvertTime(x.Event.At, zone) })
                .OrderBy(x => x.Local.TimeOfDay).ToArray();
            foreach (var cluster in points.GroupBy(x => (int)x.Local.TimeOfDay.TotalMinutes / 30))
            {
                var days = cluster.Select(x => DateOnly.FromDateTime(x.Local.DateTime)).Distinct().Count();
                if (days < 3) continue;
                var minute = (int)Math.Round(cluster.Average(x => x.Local.TimeOfDay.TotalMinutes));
                var sensor = occupancy.Where(o => rooms.GetValueOrDefault(o.DeviceId) == room &&
                    cluster.Count(x => o.At <= x.Event.At && x.Event.At - o.At <= TimeSpan.FromMinutes(5)) > 0)
                    .GroupBy(o => o.DeviceId)
                    .OrderByDescending(g => cluster.Count(x => g.Any(o => o.At <= x.Event.At && x.Event.At - o.At <= TimeSpan.FromMinutes(5))))
                    .FirstOrDefault();
                var sensorDays = sensor is null ? 0 : cluster.Select(x =>
                    sensor.Any(o => o.At <= x.Event.At && x.Event.At - o.At <= TimeSpan.FromMinutes(5))
                        ? DateOnly.FromDateTime(x.Local.DateTime) : (DateOnly?)null)
                    .Where(x => x is not null).Distinct().Count();
                var lowLight = sensor is not null && cluster.Count(x => lux.Any(l =>
                    l.DeviceId == sensor.Key && l.At <= x.Event.At && x.Event.At - l.At <= TimeSpan.FromMinutes(10) &&
                    double.Parse(l.Value, System.Globalization.CultureInfo.InvariantCulture) < 30)) >= 3;
                result.Add(new(group.Key.DeviceId, group.Key.State, new TimeOnly(minute / 60 % 24, minute % 60),
                    cluster.Count(), days, sensorDays >= 3 && group.Key.State == "ON" ? sensor?.Key : null, lowLight));
            }
        }
        return result;
    }
}
