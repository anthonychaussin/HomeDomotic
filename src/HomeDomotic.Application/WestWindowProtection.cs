using System.Text.Json;

namespace HomeDomotic.Application;

/// <summary>
/// Stub C3 (protection solaire ouest). Miroir de <see cref="EastWindowProtection"/> ;
/// non branché dans <c>AutomationEngine</c> tant que HOM-25 détient le moteur.
/// Branchement prévu : assignment.role=shutter + westWindowHeatSensorId + FacesAfternoonSun.
/// </summary>
public sealed class WestWindowProtection(IConfigStore config, IDeviceStore store)
{
    public async Task<bool> BlocksAsync(string cover, DateTimeOffset at, DateTimeOffset rise, DateTimeOffset set)
    {
        if (!EastWindowHeat.FacesAfternoonSun(at, rise, set)) return false;
        var assigned = (await config.ListAsync("assignment")).FirstOrDefault(x =>
            x.Data.GetProperty("deviceId").ValueEquals(cover) && x.Data.GetProperty("role").ValueEquals("shutter"));
        if (assigned is null || !assigned.Data.TryGetProperty("westWindowHeatSensorId", out var sensor)) return false;

        var weather = await config.GetFactAsync("weather");
        if (weather is not null && weather.Value.TryGetProperty("observedAt", out var observed) &&
            observed.TryGetDateTimeOffset(out var time) && time <= at && at - time <= TimeSpan.FromMinutes(30) &&
            weather.Value.TryGetProperty("direct_normal_irradiance", out var beam) &&
            beam.ValueKind == JsonValueKind.Number && beam.GetDouble() == 0) return false;

        var id = sensor.GetString()!;
        var device = (await store.GetDevicesAsync()).FirstOrDefault(d => d.Id == id);
        if (device is not { Availability: "online", StateFresh: true }) return true;
        var sample = await config.GetFactAsync("indoor-heat:" + id);
        if (sample is null || !sample.Value.TryGetProperty("at", out var recorded) ||
            !recorded.TryGetDateTimeOffset(out var stamp) || stamp > at || at - stamp > TimeSpan.FromMinutes(75)) return true;
        return !sample.Value.TryGetProperty("hold", out var hold) || hold.ValueKind != JsonValueKind.False;
    }
}
