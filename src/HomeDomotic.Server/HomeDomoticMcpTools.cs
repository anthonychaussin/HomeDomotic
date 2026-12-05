using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace HomeDomotic.Server;

[McpServerToolType]
public sealed class HomeDomoticMcpTools
{
    [McpServerTool, Description("Returns local MQTT connection and optional cloud relay status.")]
    public static object GetStatus(ICommandPublisher gateway, IConfiguration configuration) => new
    {
        mqttConnected = gateway.IsConnected,
        cloudEnabled = !string.IsNullOrWhiteSpace(configuration["SUPABASE_URL"])
    };

    [McpServerTool, Description("Lists Zigbee devices and their last reported states and availability. A reported state is not proof that a recent command was applied.")]
    public static Task<List<Device>> ListDevices(IDeviceStore store) => store.GetDevicesAsync();

    [McpServerTool, Description("Returns hourly local history for a device. Hours must be between 1 and 8760; defaults to 168.")]
    public static async Task<List<MetricHour>> GetDeviceHistory(
        IDeviceStore store,
        [Description("The device identifier returned by list_devices.")] string deviceId,
        [Description("Number of hours to retrieve, from 1 to 8760.")] int hours = 168)
    {
        if (!Validation.ValidId(deviceId) || hours is < 1 or > 8760)
            throw new ArgumentException("Paramètres invalides.");
        if (!await store.DeviceExistsAsync(deviceId)) throw new ArgumentException("Appareil inconnu.");
        return await store.GetMetricHoursAsync(deviceId, hours);
    }

    [McpServerTool, Description("Lists local configuration items, optionally filtered by kind.")]
    public static Task<List<ConfigItem>> ListConfig(IConfigStore store,
        [Description("Optional configuration kind, such as scenario or mode.")] string? kind = null)
        => store.ListAsync(kind);

    [McpServerTool, Description("Publishes a device command to Zigbee2MQTT. This can physically affect a device. Success confirms MQTT publication only, not the resulting device state.")]
    public static async Task<object> SetDeviceProperty(CommandService commands,
        [Description("The device identifier returned by list_devices.")] string deviceId,
        [Description("The Zigbee property to set, such as state or brightness.")] string property,
        [Description("The JSON value for the property, such as \"ON\", 120, or {\"hex\":\"#FFAA00\"}.")] JsonElement value)
    {
        await commands.ExecuteAsync(new ActionRequest(deviceId, property, value), "mcp");
        return new { published = true, deviceStateConfirmed = false };
    }
}
