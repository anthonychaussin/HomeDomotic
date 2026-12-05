using System.Text.Json;

namespace HomeDomotic.Application;

public sealed class RoomLuxService(IConfigStore config, IDeviceStore store, CommandService commands)
{
    public sealed record Step(string DeviceId, int Amount);
    public sealed record Plan(string Key, LuxAdjustment Adjustment, List<Step> Steps);

    public async Task<Plan?> PlanAsync(AutomationAction action, AutomationEvent sample, DateTimeOffset now)
    {
        if (sample.Kind != "sensor.lux" || sample.At > now || now - sample.At > TimeSpan.FromSeconds(45) ||
            !sample.Payload.TryGetProperty("deviceId", out var id) || !id.ValueEquals(action.SensorId) ||
            !sample.Payload.TryGetProperty("lux", out var reading) || reading.ValueKind != JsonValueKind.Number ||
            !reading.TryGetDouble(out var lux)) return null;

        var assignments = (await config.ListAsync("assignment")).Where(x =>
            x.Data.GetProperty("roomId").GetString() == action.RoomId).Select(x => x.Data).ToList();
        if (!assignments.Any(x => x.GetProperty("role").ValueEquals("sensor") && x.GetProperty("deviceId").ValueEquals(action.SensorId))) return null;
        var devices = await store.GetDevicesAsync();
        var sensor = devices.FirstOrDefault(d => d.Id == action.SensorId);
        if (sensor is not { Availability: "online", StateFresh: true }) return null;
        using var current = JsonDocument.Parse(sensor.State);
        if (!current.RootElement.TryGetProperty("illuminance", out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetDouble(out var actual) || actual != lux) return null;

        var lightIds = assignments.Where(x => x.GetProperty("role").ValueEquals("light"))
            .Select(x => x.GetProperty("deviceId").GetString()).ToHashSet();
        var lights = devices.Where(d => lightIds.Contains(d.Id)).Select(d => (d.Id, Brightness: OnBrightness(d)))
            .Where(x => x.Brightness.HasValue).OrderBy(x => x.Id).ToList();
        if (lights.Count == 0) return null;

        var cooking = await config.GetFactAsync("session:" + action.SessionId);
        var active = cooking?.TryGetProperty("active", out var flag) == true && flag.ValueKind == JsonValueKind.True;
        var target = active ? action.To!.Value : action.From!.Value;
        var key = "lux-control:" + action.RoomId;
        var last = await config.GetFactAsync(key);
        var prior = last?.Deserialize<LuxAdjustment>(JsonSerializerOptions.Web);
        var lamps = string.Join(",", lights.Select(x => x.Id));
        var amount = LuxControl.Step(lux, target, now, lamps, prior);
        if (amount == 0) return null;
        var steps = lights.Select(x => new Step(x.Id, Math.Clamp(amount, 1 - x.Brightness!.Value, 254 - x.Brightness.Value)))
            .Where(s => s.Amount != 0).ToList();
        return steps.Count == 0 ? null : new(key, new(now, lux, target, Math.Sign(amount), lamps), steps);
    }

    public async Task ApplyAsync(Plan plan)
    {
        await config.SetFactAsync(plan.Key, JsonSerializer.SerializeToElement(plan.Adjustment, JsonSerializerOptions.Web));
        foreach (var step in plan.Steps) await commands.StepBrightnessIfOnAsync(step.DeviceId, step.Amount);
    }

    internal static int? OnBrightness(Device device)
    {
        if (!device.StateFresh || device.Availability != "online" ||
            device.Capabilities?.Any(c => c.Property == "brightness" && c.CanWrite) != true) return null;
        using var state = JsonDocument.Parse(device.State);
        return state.RootElement.TryGetProperty("state", out var power) && power.ValueEquals("ON") &&
            state.RootElement.TryGetProperty("brightness", out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out var level) && level is >= 1 and <= 254 ? level : null;
    }
}
