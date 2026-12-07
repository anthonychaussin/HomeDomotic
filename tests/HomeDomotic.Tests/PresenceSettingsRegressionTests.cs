using System.Text.Json;
using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

/// <summary>
/// Non-régression : radars avec assignment.role = « sensor » doivent rester
/// type Presence et exposer Distance / Sensibilité en réglages wrables (range).
/// </summary>
public sealed class PresenceSettingsRegressionTests
{
    private static Device Radar(string? discovered = "presence") => new(
        "0xa4c1385f8eca4db4",
        "présence chambre",
        """{"presence":true,"fading_time":60,"detection_distance":3.13,"motion_detection_sensitivity":5,"static_detection_sensitivity":8,"indicator":"ON"}""",
        DateTimeOffset.UtcNow,
        Availability: "online",
        Capabilities:
        [
            new("presence", "binary", true, false, Values: ["true", "false"]),
            new("fading_time", "numeric", true, true, Minimum: 10, Maximum: 28800, Step: 1, Unit: "s"),
            new("detection_distance", "numeric", true, true, Minimum: 0, Maximum: 5, Step: 0.01, Unit: "m"),
            new("motion_detection_sensitivity", "numeric", true, true, Minimum: 0, Maximum: 10, Step: 1),
            new("static_detection_sensitivity", "numeric", true, true, Minimum: 0, Maximum: 10, Step: 1),
            new("indicator", "binary", true, true, Values: ["ON", "OFF"]),
            new("anti_interference", "binary", true, true, Values: ["ON", "OFF"]),
            new("battery", "numeric", true, false, Unit: "%"),
            new("linkquality", "numeric", true, false)
        ],
        DiscoveredTypeId: discovered,
        NeedsReview: false);

    [Theory]
    [InlineData(null)]
    [InlineData("sensor")]
    [InlineData("presence")]
    public void RadarKeepsPresenceTypeEvenWithSensorRole(string? role)
    {
        var device = Radar();
        using var doc = JsonDocument.Parse(device.State);
        Assert.Equal(DeviceTypeCatalog.Presence, DeviceProfileResolver.ResolveTypeId(device, role, doc.RootElement));
    }

    [Fact]
    public void SensorRoleStillYieldsWritableDistanceAndSensitivitySettings()
    {
        var profile = DeviceProfileResolver.Resolve(Radar(), role: "sensor");
        Assert.Equal(DeviceTypeCatalog.Presence, profile.TypeId);
        Assert.Equal("Radar de présence", profile.TypeLabel);

        foreach (var prop in new[]
                 {
                     "fading_time", "detection_distance",
                     "motion_detection_sensitivity", "static_detection_sensitivity"
                 })
        {
            var setting = Assert.Single(profile.Settings, s => s.Property == prop && s.Write);
            Assert.Equal("range", setting.Ui);
        }

        Assert.Contains(profile.Settings, s => s.Property == "detection_distance" && s.Label == "Distance");
        Assert.Contains(profile.Settings, s => s.Property == "motion_detection_sensitivity" && s.Label.Contains("Sensibilité"));
        Assert.Contains(profile.Settings, s => s.Property == "indicator" && s.Write && s.Label == "Voyant");
    }

    [Fact]
    public void ClimateOnlySensorWithoutPresenceSettingsStaysClimate()
    {
        var device = new Device(
            "0xclimate", "Capteur Salon",
            """{"temperature":21.5,"humidity":48,"occupancy":false}""",
            DateTimeOffset.UtcNow,
            Capabilities:
            [
                new("temperature", "numeric", true, false, Unit: "°C"),
                new("humidity", "numeric", true, false, Unit: "%"),
                new("occupancy", "binary", true, false),
                new("battery", "numeric", true, false, Unit: "%")
            ],
            DiscoveredTypeId: "climate_sensor");
        var profile = DeviceProfileResolver.Resolve(device, role: "sensor");
        Assert.Equal(DeviceTypeCatalog.ClimateSensor, profile.TypeId);
        Assert.DoesNotContain(profile.Settings, s => s.Property == "detection_distance");
    }
}
