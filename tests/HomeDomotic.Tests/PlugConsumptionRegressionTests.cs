using System.Text.Json;
using HomeDomotic.Domain;
using HomeDomotic.Infrastructure;
using Xunit;

namespace HomeDomotic.Tests;

/// <summary>
/// Garde-fou : les prises avec mesure de puissance exposent <c>power</c> en lecture
/// (données du graphique détail), les prises sans puissance ne l’exposent pas.
/// </summary>
public sealed class PlugConsumptionRegressionTests
{
    private static JsonElement LoadHerdsman()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "z2m-herdsman-sample.json");
        if (!File.Exists(path))
            path = Path.GetFullPath(Path.Combine("..", "..", "..", "fixtures", "z2m-herdsman-sample.json"));
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    }

    private static (ZigbeeInventoryEntry Entry, ResolvedDeviceProfile Profile) ProfileFor(string tag, string? role = null)
    {
        var devices = LoadHerdsman().GetProperty("devices");
        var el = devices.EnumerateArray().Single(d => d.GetProperty("_hom43").GetProperty("tag").GetString() == tag);
        var entry = ZigbeeCapabilityMapper.TryParseInventoryEntry(el)!;
        var device = new Device(
            entry.IeeeAddress, entry.FriendlyName, "{}", DateTimeOffset.UtcNow,
            Availability: "online",
            Capabilities: entry.Capabilities,
            IeeeAddress: entry.IeeeAddress,
            DiscoveredTypeId: entry.Classification.TypeId,
            NeedsReview: entry.Classification.NeedsReview);
        return (entry, DeviceProfileResolver.Resolve(device, role));
    }

    [Fact]
    public void SwitchPlug_with_power_exposes_power_measure()
    {
        var (entry, profile) = ProfileFor("switch_plug", "plug");
        Assert.Equal(DeviceTypeCatalog.Switch, profile.TypeId);
        Assert.Contains(entry.Capabilities, c => c.Property == "power" && c.CanRead);
        Assert.Contains(profile.Measures, m => m.Property == "power" && !m.Write);
    }

    [Fact]
    public void Switch_without_power_hides_power_measure()
    {
        var (entry, profile) = ProfileFor("switch_onoff_only", "plug");
        Assert.Equal(DeviceTypeCatalog.Switch, profile.TypeId);
        Assert.DoesNotContain(entry.Capabilities, c => c.Property == "power");
        Assert.DoesNotContain(profile.Measures, m => m.Property == "power");
    }
}
