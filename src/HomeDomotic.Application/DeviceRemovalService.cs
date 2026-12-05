namespace HomeDomotic.Application;

public sealed class DeviceRemovalService(IDeviceStore devices, IConfigStore configs, IDeviceRemovalGateway gateway)
{
    public async Task<bool> RemoveAsync(string id, CancellationToken token = default)
    {
        if (!Validation.ValidId(id)) throw new ArgumentException("Identifiant d'appareil invalide.");
        if (!await devices.DeviceExistsAsync(id)) return false;
        await gateway.RemoveIfPairedAsync(id, token);
        foreach (var assignment in (await configs.ListAsync("assignment"))
                     .Where(item => item.Data.TryGetProperty("deviceId", out var deviceId) && deviceId.GetString() == id))
            await configs.DeleteLocalAsync(assignment.Id);
        return await devices.DeleteDeviceAsync(id);
    }
}
