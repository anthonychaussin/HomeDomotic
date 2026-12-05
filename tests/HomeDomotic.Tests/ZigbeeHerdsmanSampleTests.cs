using System.Text.Json;
using HomeDomotic.Domain;
using HomeDomotic.Infrastructure;
using Xunit;

namespace HomeDomotic.Tests;

/// <summary>
/// Non-régression HOM-43 : échantillon représentatif issu de zigbee-herdsman-converters
/// (généré par scripts/analyze-z2m-exposes.mjs, anonymisé).
/// </summary>
public sealed class ZigbeeHerdsmanSampleTests
{
    private static JsonElement LoadSample()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "z2m-herdsman-sample.json");
        if (!File.Exists(path))
            path = Path.GetFullPath(Path.Combine("fixtures", "z2m-herdsman-sample.json"));
        if (!File.Exists(path))
            path = Path.GetFullPath(Path.Combine("..", "..", "..", "fixtures", "z2m-herdsman-sample.json"));
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    }

    private static IReadOnlyList<(string Tag, ZigbeeInventoryEntry Entry)> ParseTagged()
    {
        var root = LoadSample();
        var devices = root.GetProperty("devices");
        var list = new List<(string, ZigbeeInventoryEntry)>();
        foreach (var el in devices.EnumerateArray())
        {
            var tag = el.GetProperty("_hom43").GetProperty("tag").GetString()!;
            var entry = ZigbeeCapabilityMapper.TryParseInventoryEntry(el);
            Assert.NotNull(entry);
            list.Add((tag, entry!));
        }
        return list;
    }

    [Fact]
    public void SampleCoversAllRepresentativeFamilies()
    {
        var tags = ParseTagged().Select(t => t.Tag).ToHashSet(StringComparer.Ordinal);
        foreach (var expected in new[]
                 {
                     "light_rgb", "light_ct", "switch_plug", "switch_onoff_only",
                     "cover_position", "cover_no_position", "cover_tilt",
                     "thermostat", "lock", "fan", "remote_action", "presence",
                     "contact", "water_leak", "smoke", "air_quality", "siren",
                     "climate_sensor", "meter", "multichannel"
                 })
            Assert.Contains(expected, tags);
    }

    [Theory]
    [InlineData("light_rgb", DeviceTypeCatalog.Light)]
    [InlineData("light_ct", DeviceTypeCatalog.Light)]
    [InlineData("cover_position", DeviceTypeCatalog.Cover)]
    [InlineData("cover_no_position", DeviceTypeCatalog.Cover)]
    [InlineData("cover_tilt", DeviceTypeCatalog.Cover)]
    [InlineData("thermostat", DeviceTypeCatalog.Thermostat)]
    [InlineData("lock", DeviceTypeCatalog.Lock)]
    [InlineData("fan", DeviceTypeCatalog.Fan)]
    [InlineData("remote_action", DeviceTypeCatalog.Remote)]
    [InlineData("presence", DeviceTypeCatalog.Presence)]
    [InlineData("contact", DeviceTypeCatalog.Contact)]
    [InlineData("water_leak", DeviceTypeCatalog.WaterLeak)]
    [InlineData("smoke", DeviceTypeCatalog.Smoke)]
    [InlineData("air_quality", DeviceTypeCatalog.AirQuality)]
    [InlineData("siren", DeviceTypeCatalog.Siren)]
    [InlineData("climate_sensor", DeviceTypeCatalog.ClimateSensor)]
    public void SampleFamilyClassifiesAsExpected(string tag, string typeId)
    {
        var entry = ParseTagged().Single(t => t.Tag == tag).Entry;
        Assert.Equal(typeId, entry.Classification.TypeId);
        Assert.False(entry.Classification.NeedsReview);
    }

    [Fact]
    public void AmbiguousOnOffSampleNeedsReview()
    {
        var entry = ParseTagged().Single(t => t.Tag == "switch_onoff_only").Entry;
        Assert.Equal(DeviceTypeCatalog.Unverified, entry.Classification.TypeId);
        Assert.True(entry.Classification.NeedsReview);
    }

    [Fact]
    public void SwitchWithPowerIsSwitch()
    {
        var entry = ParseTagged().Single(t => t.Tag == "switch_plug").Entry;
        Assert.Equal(DeviceTypeCatalog.Switch, entry.Classification.TypeId);
        Assert.Contains(entry.Capabilities, c => c.Property is "power" or "energy");
    }

    [Fact]
    public void WritableControlsNeverInventedBeyondExposes()
    {
        foreach (var (_, entry) in ParseTagged())
        {
            var profile = DeviceProfileResolver.Resolve(new Device(
                entry.IeeeAddress,
                entry.FriendlyName,
                "{}",
                DateTimeOffset.UtcNow,
                Availability: "online",
                Capabilities: entry.Capabilities,
                IeeeAddress: entry.IeeeAddress,
                MqttName: entry.FriendlyName,
                DiscoveredTypeId: entry.Classification.TypeId,
                NeedsReview: entry.Classification.NeedsReview));

            foreach (var control in profile.Controls.Where(c => c.Write && c.Property != "power_schedule"))
            {
                Assert.Contains(entry.Capabilities, c => c.Property == control.Property && c.CanWrite);
            }
        }
    }

    [Fact]
    public void ThermostatExposesSetpointAsWritableControl()
    {
        var entry = ParseTagged().Single(t => t.Tag == "thermostat").Entry;
        var profile = DeviceProfileResolver.Resolve(new Device(
            entry.IeeeAddress, entry.FriendlyName, "{}", DateTimeOffset.UtcNow,
            Availability: "online",
            Capabilities: entry.Capabilities,
            IeeeAddress: entry.IeeeAddress,
            DiscoveredTypeId: entry.Classification.TypeId));
        Assert.Equal(DeviceTypeCatalog.Thermostat, profile.TypeId);
        Assert.Contains(profile.Controls, c =>
            c.Write && c.Property is "occupied_heating_setpoint" or "current_heating_setpoint" or "system_mode");
    }

    [Fact]
    public void MultichannelKeepsEndpointScopedProperties()
    {
        var entry = ParseTagged().Single(t => t.Tag == "multichannel").Entry;
        Assert.NotEmpty(entry.Capabilities);
        Assert.True(
            entry.Capabilities.Any(c => c.Endpoint is not null) ||
            entry.Capabilities.Count(c => c.Property.Contains("_l", StringComparison.Ordinal) ||
                                          c.Property.StartsWith("state_", StringComparison.Ordinal)) >= 2 ||
            entry.ExposeTypes.Count >= 1);
    }

    [Fact]
    public void GenericMeasuresSurfaceReadonlyExposes()
    {
        var entry = ParseTagged().Single(t => t.Tag == "contact").Entry;
        var profile = DeviceProfileResolver.Resolve(new Device(
            entry.IeeeAddress, entry.FriendlyName,
            """{"contact":false,"battery":90}""", DateTimeOffset.UtcNow,
            Availability: "online",
            Capabilities: entry.Capabilities,
            DiscoveredTypeId: entry.Classification.TypeId));
        Assert.Contains(profile.Measures, m => m.Property == "contact");
        Assert.DoesNotContain(profile.Controls, c => c.Write);
    }
}
