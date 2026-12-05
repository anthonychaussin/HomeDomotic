namespace HomeDomotic.Application;

public sealed class DeviceNamingService(IDeviceStore devices)
{
    public Task<bool> RenameAsync(string id, string? name) =>
        devices.RenameDeviceAsync(id, DeviceName.Parse(name).Value);
}
