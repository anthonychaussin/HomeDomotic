using System.Text.Json;
using HomeDomotic.Domain;
using HomeDomotic.Infrastructure;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class LedIndicatorTests
{
    private static JsonElement LoadFixture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "z2m-bridge-devices.json");
        if (!File.Exists(path))
            path = Path.GetFullPath(Path.Combine("..", "..", "..", "fixtures", "z2m-bridge-devices.json"));
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    }

    private static ZigbeeInventoryEntry Entry(string friendlyName) =>
        LoadFixture().EnumerateArray()
            .Select(el => ZigbeeCapabilityMapper.TryParseInventoryEntry(el))
            .Single(e => e?.FriendlyName == friendlyName)!;

    private static ResolvedDeviceProfile Profile(ZigbeeInventoryEntry entry, string? stateJson = null)
    {
        var device = new Device(
            entry.IeeeAddress, entry.FriendlyName, stateJson ?? "{}", DateTimeOffset.UtcNow,
            Capabilities: entry.Capabilities,
            DiscoveredTypeId: entry.Classification.TypeId);
        return DeviceProfileResolver.Resolve(device);
    }

    [Theory]
    [InlineData("off", "Toujours éteint")]
    [InlineData("on", "Toujours allumé")]
    [InlineData("on/off", "Allumé quand la prise est allumée")]
    [InlineData("off/on", "Allumé quand éteinte")]
    public void ValueLabelsMatchAnthonyWording(string raw, string expected) =>
        Assert.Equal(expected, LedIndicatorCatalog.ValueLabel(raw));

    [Fact]
    public void KnownLedPropertiesAreRecognized()
    {
        foreach (var p in new[]
                 {
                     "indicator_mode", "led_indicator", "backlight_mode", "led_disabled_night",
                     "power_outage_indicator", "indicator", "led_enable", "led_in_dark", "led_if_on",
                     "backlight", "led_control", "status_led", "led_state", "light_indicator", "led_mode"
                 })
            Assert.True(LedIndicatorCatalog.IsLedProperty(p), p);
        Assert.False(LedIndicatorCatalog.IsLedProperty("state"));
        Assert.False(LedIndicatorCatalog.IsLedProperty("power"));
    }

    [Fact]
    public void NousA7ZShowsVoyantFromIndicatorMode()
    {
        var entry = Entry("aquarium-nous");
        Assert.Contains(entry.Capabilities, c => c.Property == "indicator_mode" && c.CanWrite);
        var profile = Profile(entry, """{"state":"ON","indicator_mode":"off"}""");
        Assert.Equal(DeviceTypeCatalog.Switch, profile.TypeId);
        var voyant = Assert.Single(profile.Settings, s => s.Property == "indicator_mode" && s.Write);
        Assert.Equal("Voyant", voyant.Label);
        Assert.DoesNotContain(profile.Settings, s => LedIndicatorCatalog.IsLedProperty(s.Property) && s.Property != "indicator_mode");
    }

    [Fact]
    public void LegrandPlugShowsLedInDarkAndLedIfOn()
    {
        var entry = Entry("prise-legrand");
        Assert.Equal(DeviceTypeCatalog.Switch, entry.Classification.TypeId);
        Assert.Contains(entry.Capabilities, c => c.Property == "led_in_dark" && c.CanWrite);
        Assert.Contains(entry.Capabilities, c => c.Property == "led_if_on" && c.CanWrite);
        var profile = Profile(entry, """{"state":"ON","led_in_dark":"OFF","led_if_on":"ON"}""");
        Assert.Contains(profile.Settings, s => s.Property == "led_in_dark" && s.Write && s.Label == "Voyant dans le noir");
        Assert.Contains(profile.Settings, s => s.Property == "led_if_on" && s.Write && s.Label == "Voyant quand allumée");
    }

    [Fact]
    public void AvattoPlugShowsBacklightModeAsVoyant()
    {
        var entry = Entry("prise-avatto");
        Assert.Equal(DeviceTypeCatalog.Switch, entry.Classification.TypeId);
        Assert.Contains(entry.Capabilities, c => c.Property == "backlight_mode" && c.CanWrite);
        var profile = Profile(entry, """{"state":"OFF","backlight_mode":"ON"}""");
        var voyant = Assert.Single(profile.Settings, s => s.Property == "backlight_mode" && s.Write);
        Assert.Equal("Voyant", voyant.Label);
    }

    [Fact]
    public void IkeaOutletShowsLedEnableAsVoyant()
    {
        var entry = Entry("prise-ikea");
        Assert.Equal(DeviceTypeCatalog.Switch, entry.Classification.TypeId);
        Assert.Contains(entry.Capabilities, c => c.Property == "led_enable" && c.CanWrite);
        var profile = Profile(entry);
        var voyant = Assert.Single(profile.Settings, s => s.Property == "led_enable" && s.Write);
        Assert.Equal("Voyant", voyant.Label);
    }

    [Fact]
    public void LedSettingNeverInventedWithoutWritableCapability()
    {
        var caps = new[]
        {
            new DeviceCapability("state", "binary", true, true, Values: ["ON", "OFF"])
        };
        var device = new Device("0xplug", "prise", """{"state":"ON"}""", DateTimeOffset.UtcNow,
            Capabilities: caps, DiscoveredTypeId: DeviceTypeCatalog.Switch);
        var profile = DeviceProfileResolver.Resolve(device);
        Assert.DoesNotContain(profile.Settings, s => LedIndicatorCatalog.IsLedProperty(s.Property));
    }

    [Fact]
    public void ReadonlyLedPropertyIsNotASetting()
    {
        var caps = new[]
        {
            new DeviceCapability("state", "binary", true, true, Values: ["ON", "OFF"]),
            new DeviceCapability("indicator_mode", "enum", true, false, Values: ["off", "on"])
        };
        var device = new Device("0xplug", "prise", """{"state":"ON"}""", DateTimeOffset.UtcNow,
            Capabilities: caps, DiscoveredTypeId: DeviceTypeCatalog.Switch);
        var profile = DeviceProfileResolver.Resolve(device);
        Assert.DoesNotContain(profile.Settings, s => s.Property == "indicator_mode" && s.Write);
    }
}
