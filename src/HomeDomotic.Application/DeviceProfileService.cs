using System.Globalization;
using System.Text.Json;

namespace HomeDomotic.Application;

public sealed class DeviceProfileService(IDeviceStore devices, IConfigStore config)
{
    public async Task<IReadOnlyList<ResolvedDeviceProfile>> ListAsync()
    {
        var allDevices = await devices.GetDevicesAsync();
        var assignments = new Dictionary<string, ConfigItem>(StringComparer.Ordinal);
        foreach (var a in await config.ListAsync("assignment"))
        {
            if (a.Deleted || !a.Data.TryGetProperty("deviceId", out var idEl)) continue;
            var id = idEl.GetString();
            if (!string.IsNullOrEmpty(id)) assignments[id] = a;
        }
        var schedules = new Dictionary<string, ConfigItem>(StringComparer.Ordinal);
        foreach (var s in await config.ListAsync("device_schedule"))
        {
            if (s.Deleted || !s.Data.TryGetProperty("deviceId", out var idEl)) continue;
            var id = idEl.GetString();
            if (!string.IsNullOrEmpty(id)) schedules[id] = s;
        }
        var list = new List<ResolvedDeviceProfile>();
        foreach (var device in allDevices)
        {
            assignments.TryGetValue(device.Id, out var asg);
            string? role = null;
            if (asg is not null && asg.Data.TryGetProperty("role", out var roleEl))
                role = roleEl.GetString();
            // Convention cover toujours active (rouleau Z2M ↔ % ouverture).
            var profile = DeviceProfileResolver.Resolve(device, role, closureScale: true);
            if (schedules.TryGetValue(device.Id, out var sched))
                profile = profile with { Schedule = sched.Data.Clone(), ScheduleId = sched.Id.ToString() };
            list.Add(profile);
        }
        return list;
    }

    public async Task<ResolvedDeviceProfile?> GetAsync(string id)
    {
        var all = await ListAsync();
        return all.FirstOrDefault(p => p.DeviceId == id);
    }

    public async Task<Dictionary<string, object?>> StatsAsync(string deviceId)
    {
        var profile = await GetAsync(deviceId);
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (profile is null) return result;
        var berlin = TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "W. Europe Standard Time" : "Europe/Berlin");
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, berlin);
        var startToday = TimeZoneInfo.ConvertTime(
            new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset), berlin).ToUniversalTime();
        var startWeek = startToday.AddDays(-((int)now.DayOfWeek + 6) % 7);

        if (profile.Stats.Contains("on_time_today") || profile.Stats.Contains("on_time_week"))
        {
            var events = await devices.GetMetricEventsAsync(deviceId, 400);
            var onToday = EstimateOnMinutes(events, startToday, DateTimeOffset.UtcNow, profile);
            var onWeek = EstimateOnMinutes(events, startWeek, DateTimeOffset.UtcNow, profile);
            if (profile.Stats.Contains("on_time_today"))
                result["on_time_today"] = new { minutes = onToday, label = FormatDuration(onToday) };
            if (profile.Stats.Contains("on_time_week"))
                result["on_time_week"] = new { minutes = onWeek, label = FormatDuration(onWeek) };
            if (profile.Stats.Contains("energy_estimate"))
            {
                // Estimation grossière : 9 W LED × heures
                var kwh = Math.Round(onToday / 60.0 * 0.009, 3);
                result["energy_estimate"] = new { kwh, label = kwh.ToString("0.###", CultureInfo.GetCultureInfo("fr-FR")) + " kWh (estim.)" };
            }
        }
        return result;
    }

    private static int EstimateOnMinutes(
        List<MetricEvent> events, DateTimeOffset from, DateTimeOffset to, ResolvedDeviceProfile profile)
    {
        // events: property/state samples — approx via history buckets if present
        var stateEvents = events
            .Where(e => e.Property is "state" or "brightness")
            .OrderBy(e => e.RecordedAt)
            .ToList();
        if (stateEvents.Count == 0)
        {
            var stateVal = profile.Controls.FirstOrDefault(c => c.Property == "state")?.Value;
            var on = stateVal is { } v && v.ValueKind == JsonValueKind.String && v.GetString() == "ON";
            return on ? (int)Math.Max(0, (to - from).TotalMinutes) : 0;
        }
        var minutes = 0.0;
        var cursor = from;
        var isOn = false;
        var before = stateEvents.LastOrDefault(e => e.RecordedAt < from);
        if (before is not null) isOn = IsOn(before);
        foreach (var ev in stateEvents.Where(e => e.RecordedAt >= from && e.RecordedAt <= to))
        {
            if (isOn) minutes += (ev.RecordedAt - cursor).TotalMinutes;
            isOn = IsOn(ev);
            cursor = ev.RecordedAt;
        }
        if (isOn) minutes += (to - cursor).TotalMinutes;
        return (int)Math.Round(Math.Max(0, minutes));
    }

    private static bool IsOn(MetricEvent ev)
    {
        if (ev.Value.ValueKind == JsonValueKind.String)
            return string.Equals(ev.Value.GetString(), "ON", StringComparison.OrdinalIgnoreCase);
        if (ev.Value.ValueKind == JsonValueKind.Number && ev.Value.TryGetDouble(out var n))
            return n > 0;
        if (ev.Value.ValueKind == JsonValueKind.True) return true;
        return false;
    }

    private static string FormatDuration(int minutes)
    {
        if (minutes < 60) return minutes + " min";
        var h = minutes / 60;
        var m = minutes % 60;
        return m == 0 ? h + " h" : h + " h " + m + " min";
    }
}
