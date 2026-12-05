using System.Text.Json;
using HomeDomotic.Domain;
using HomeDomotic.Infrastructure;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class DeviceInteractionTests
{
    private static JsonElement LoadHerdsman()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "z2m-herdsman-sample.json");
        if (!File.Exists(path))
            path = Path.GetFullPath(Path.Combine("..", "..", "..", "fixtures", "z2m-herdsman-sample.json"));
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    }

    private static (ZigbeeInventoryEntry Entry, ResolvedDeviceProfile Profile) ProfileFor(string tag)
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
        return (entry, DeviceProfileResolver.Resolve(device));
    }

    [Theory]
    [InlineData("thermostat", "occupied_heating_setpoint", "action")]
    [InlineData("thermostat", "local_temperature", "trigger")]
    [InlineData("lock", "state", "action")]
    [InlineData("fan", "state", "action")]
    [InlineData("contact", "contact", "trigger")]
    [InlineData("contact", "contact", "condition")]
    [InlineData("water_leak", "water_leak", "trigger")]
    [InlineData("smoke", "smoke", "trigger")]
    [InlineData("air_quality", "air_quality", "condition")]
    public void ScenarioOptionsIncludeExpectedSlots(string tag, string property, string slot)
    {
        var (_, profile) = ProfileFor(tag);
        Assert.NotNull(profile.ScenarioOptions);
        Assert.Contains(profile.ScenarioOptions!, o =>
            o.Slot == slot && o.Property == property);
    }

    [Fact]
    public void ThermostatControlsExposeSetpointAndMode()
    {
        var (_, profile) = ProfileFor("thermostat");
        Assert.Equal(DeviceTypeCatalog.Thermostat, profile.TypeId);
        Assert.Contains(profile.Controls, c => c.Write &&
            c.Property is "occupied_heating_setpoint" or "current_heating_setpoint" or "system_mode");
    }

    [Fact]
    public void LockAndFanHaveWritablePrimaryControls()
    {
        var (_, lockProfile) = ProfileFor("lock");
        Assert.Contains(lockProfile.Controls, c => c.Write && c.Property is "state" or "lock_state");
        var (_, fanProfile) = ProfileFor("fan");
        Assert.Contains(fanProfile.Controls, c => c.Write && c.Property is "state" or "fan_mode" or "percentage");
    }

    [Fact]
    public void LightColorIsWritableControlWhenExposed()
    {
        var (entry, profile) = ProfileFor("light_rgb");
        Assert.Contains(entry.Capabilities, c => c.Property == "color" && c.CanWrite);
        Assert.Contains(profile.Controls, c => c.Property == "color" && c.Write && c.Ui == "color");
    }

    [Fact]
    public void CoverTiltIsControlWhenExposed()
    {
        var (_, profile) = ProfileFor("cover_tilt");
        Assert.Equal(DeviceTypeCatalog.Cover, profile.TypeId);
        Assert.Contains(profile.Controls, c => c.Property == "tilt" && c.Write);
    }

    [Fact]
    public void ContactMeasuresSurfaceInProfile()
    {
        var (_, profile) = ProfileFor("contact");
        Assert.Equal(DeviceTypeCatalog.Contact, profile.TypeId);
        Assert.Contains(profile.Measures, m => m.Property == "contact");
        Assert.Contains(profile.ScenarioOptions!, o => o.Slot == "trigger" && o.Property == "contact");
        Assert.DoesNotContain(profile.Controls, c => c.Write);
    }

    [Fact]
    public void ListAndTextAreUnsupportedNotControls()
    {
        var caps = new[]
        {
            new DeviceCapability("pin_code", "text", true, false),
            new DeviceCapability("level_config", "composite", true, false),
            new DeviceCapability("state", "binary", true, true, Values: ["ON", "OFF"])
        };
        var device = new Device("0xtest", "t", """{"state":"ON"}""", DateTimeOffset.UtcNow,
            Capabilities: caps, DiscoveredTypeId: DeviceTypeCatalog.Switch);
        var profile = DeviceProfileResolver.Resolve(device);
        Assert.DoesNotContain(profile.Controls, c => c.Property is "pin_code" or "level_config");
        Assert.Contains(profile.UnsupportedControls!, u => u.Property == "pin_code");
        Assert.Contains(profile.UnsupportedControls!, u => u.Property == "level_config");
    }

    [Fact]
    public void GuidedActionsNeverIncludeNonWritable()
    {
        foreach (var tag in new[] { "thermostat", "lock", "fan", "siren", "contact", "light_rgb", "cover_tilt" })
        {
            var (entry, profile) = ProfileFor(tag);
            foreach (var opt in profile.ScenarioOptions!.Where(o => o.Slot == "action"))
            {
                Assert.Contains(entry.Capabilities, c => c.Property == opt.Property && c.CanWrite);
            }
        }
    }
}
