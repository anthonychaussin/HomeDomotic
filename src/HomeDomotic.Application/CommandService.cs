using System.Text.Json;

namespace HomeDomotic.Application;

public sealed class CommandService(IDeviceStore store, ICommandPublisher gateway, IApplicationLog log)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> deviceLocks = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> explicitUntil = new();

    public async Task FadeOffAsync(string deviceId, int minutes)
    {
        var gate = deviceLocks.GetOrAdd(deviceId, _ => new SemaphoreSlim(1));
        await gate.WaitAsync();
        try
        {
            await gateway.PublishAsync($"zigbee2mqtt/{deviceId}/set", new { state = "OFF", transition = minutes * 60 });
            try { await store.RecordCommandAsync(deviceId, "automation", DateTimeOffset.UtcNow); }
            catch (Exception error) { log.CommandHistoryFailed(error, deviceId); }
        }
        finally { gate.Release(); }
    }

    public async Task StartLightAsync(string deviceId, int brightness)
    {
        var gate = deviceLocks.GetOrAdd(deviceId, _ => new SemaphoreSlim(1));
        await gate.WaitAsync();
        try
        {
            await gateway.PublishAsync($"zigbee2mqtt/{deviceId}/set", new { state = "ON", brightness });
            try { await store.RecordCommandAsync(deviceId, "automation", DateTimeOffset.UtcNow); }
            catch (Exception error) { log.CommandHistoryFailed(error, deviceId); }
        }
        finally { gate.Release(); }
    }

    public async Task StepBrightnessIfOnAsync(string deviceId, int amount)
    {
        var gate = deviceLocks.GetOrAdd(deviceId, _ => new SemaphoreSlim(1));
        await gate.WaitAsync();
        try
        {
            var device = (await store.GetDevicesAsync()).FirstOrDefault(d => d.Id == deviceId);
            if (device is null || RoomLuxService.OnBrightness(device) is not int level) return;
            var step = Math.Clamp(amount, 1 - level, 254 - level);
            if (step == 0) return;
            await gateway.PublishAsync($"zigbee2mqtt/{deviceId}/set", new { brightness_step = step, transition = 3 });
            try { await store.RecordCommandAsync(deviceId, "automation", DateTimeOffset.UtcNow); }
            catch (Exception error) { log.CommandHistoryFailed(error, deviceId); }
        }
        finally { gate.Release(); }
    }

    public async Task ApplyWakeStepAsync(ActiveRamp ramp, int step)
    {
        var gate = deviceLocks.GetOrAdd(ramp.DeviceId, _ => new SemaphoreSlim(1));
        await gate.WaitAsync();
        try
        {
            var at = DateTimeOffset.UtcNow;
            var payload = new { state = "ON", brightness = ramp.BrightnessAt(step), color = new { hex = ramp.WakeColorAt(step) } };
            await gateway.PublishAsync($"zigbee2mqtt/{ramp.DeviceId}/set", payload);
            explicitUntil[ramp.DeviceId] = at.AddSeconds(15);
            try { await store.RecordCommandAsync(ramp.DeviceId, "automation", at); }
            catch (Exception error) { log.CommandHistoryFailed(error, ramp.DeviceId); }
        }
        finally { gate.Release(); }
    }

    public async Task OpenForSunAsync(string deviceId, Func<Task<bool>> stillAllowed, Func<Task> published)
    {
        var gate = deviceLocks.GetOrAdd(deviceId, _ => new SemaphoreSlim(1));
        await gate.WaitAsync();
        try
        {
            if (await stillAllowed())
            {
                await PublishAsync(new(deviceId, "state", JsonSerializer.SerializeToElement("OPEN")), "automation");
                await published();
            }
        }
        finally { gate.Release(); }
    }

    public async Task ApplyDefaultWhiteAsync(string deviceId, int mired)
    {
        var gate = deviceLocks.GetOrAdd(deviceId, _ => new SemaphoreSlim(1));
        await gate.WaitAsync();
        try
        {
            if (explicitUntil.TryGetValue(deviceId, out var until) && until > DateTimeOffset.UtcNow) return;
            var device = (await store.GetDevicesAsync()).FirstOrDefault(d => d.Id == deviceId);
            if (device is not { Availability: "online", StateFresh: true }) return;
            using var state = JsonDocument.Parse(device.State);
            if (!state.RootElement.TryGetProperty("state", out var power) || !power.ValueEquals("ON")) return;
            await PublishAsync(new(deviceId, "color_temp", JsonSerializer.SerializeToElement(mired)), "automation");
        }
        finally { gate.Release(); }
    }

    public async Task RestoreIfCurrentAsync(ActionRequest action, Func<Task<bool>> stillCurrent)
    {
        var gate = deviceLocks.GetOrAdd(action.DeviceId, _ => new SemaphoreSlim(1));
        await gate.WaitAsync();
        try
        {
            if (await stillCurrent())
                await gateway.PublishTrackedAsync($"zigbee2mqtt/{action.DeviceId}/set",
                    new Dictionary<string, JsonElement> { [action.Property] = action.Value }, "recovery", DateTimeOffset.UtcNow, null);
        }
        finally { gate.Release(); }
    }

    public async Task ExecuteAsync(ActionRequest action, string source = "manual", DateTimeOffset? issued = null, Guid? requestId = null)
    {
        if (!Validation.ValidId(action.DeviceId) || !Validation.ValidProperty(action.Property) ||
            !Validation.ValidActionValue(action.Property, action.Value))
            throw new ArgumentException("Commande invalide. Pour color, utiliser {\"hex\":\"#RRGGBB\"}.");
        if (!await store.DeviceExistsAsync(action.DeviceId)) throw new ArgumentException("Appareil inconnu.");
        var gate = deviceLocks.GetOrAdd(action.DeviceId, _ => new SemaphoreSlim(1));
        await gate.WaitAsync();
        try
        {
            await PublishAsync(action, source, issued, requestId);
            if (action.Property is "color" or "color_temp")
                explicitUntil[action.DeviceId] = DateTimeOffset.UtcNow.AddSeconds(15);
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Les clients envoient le % d’ouverture pour <c>position</c> ; Z2M attend le déploiement du rouleau.
    /// Pour OPEN/CLOSE, on publie aussi la butée rouleau : avec <c>invert_cover</c>, le <c>state</c> Z2M
    /// est souvent faux et OPEN/CLOSE seuls sont alors ignorés en butée.
    /// </summary>
    private async Task<(ActionRequest Action, Dictionary<string, JsonElement>? Extra)> ToWireAsync(ActionRequest action)
    {
        var device = (await store.GetDevicesAsync()).FirstOrDefault(d => d.Id == action.DeviceId);
        if (device is null) return (action, null);

        // Sirène : un mode string → objet warning Z2M minimal.
        if (action.Property == "warning" && action.Value.ValueKind == JsonValueKind.String)
        {
            var mode = action.Value.GetString() ?? "stop";
            var warning = JsonSerializer.SerializeToElement(new
            {
                mode,
                level = "medium",
                strobe = false,
                duration = mode is "stop" or "idle" ? 0 : 10
            });
            return (action with { Value = warning }, null);
        }

        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(device.State) ? "{}" : device.State);
        var typeId = DeviceProfileResolver.ResolveTypeId(device, null, doc.RootElement);
        if (typeId != DeviceTypeCatalog.Cover) return (action, null);

        if (action.Property == "position" && action.Value.ValueKind == JsonValueKind.Number &&
            action.Value.TryGetInt32(out var openPct))
        {
            var roller = CoverSemantics.ToRollerPosition(openPct);
            return (action with { Value = JsonSerializer.SerializeToElement(roller) }, null);
        }

        if (action.Property == "state" && action.Value.ValueKind == JsonValueKind.String)
        {
            var st = action.Value.GetString();
            // Rouleau : 0 = ouvert, 100 = fermé (convention invert_cover / CoverSemantics)
            if (st == "OPEN")
                return (action, new Dictionary<string, JsonElement>
                {
                    ["state"] = action.Value,
                    ["position"] = JsonSerializer.SerializeToElement(0)
                });
            if (st == "CLOSE")
                return (action, new Dictionary<string, JsonElement>
                {
                    ["state"] = action.Value,
                    ["position"] = JsonSerializer.SerializeToElement(100)
                });
        }

        return (action, null);
    }

    private async Task PublishAsync(ActionRequest action, string source, DateTimeOffset? issued = null, Guid? requestId = null)
    {
        var at = DateTimeOffset.UtcNow;
        var (wire, extra) = await ToWireAsync(action);
        var payload = extra ?? new Dictionary<string, JsonElement> { { wire.Property, wire.Value } };
        await gateway.PublishTrackedAsync($"zigbee2mqtt/{wire.DeviceId}/set", payload, source, issued ?? at, requestId);
        try { await store.RecordCommandAsync(wire.DeviceId, source, at); }
        catch (Exception error) { log.CommandHistoryFailed(error, wire.DeviceId); }
    }
}

