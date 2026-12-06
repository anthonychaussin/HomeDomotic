using HomeDomotic.Domain;
using System.Text.Json;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class SensorHeightCorrectionTests
{
    [Fact]
    public void Default_height_equals_reference_no_temperature_change()
    {
        var t = SensorHeightCorrection.CorrectTemperature(20.5, 1.1);
        Assert.Equal(20.5, t, 6);
    }

    [Fact]
    public void Sensor_lower_than_ref_raises_temperature()
    {
        // h=0.1 m, h_ref=1.1, G=1 → +1 °C
        var t = SensorHeightCorrection.CorrectTemperature(20, 0.1, 1.1, 1);
        Assert.Equal(21, t, 6);
    }

    [Fact]
    public void Sensor_higher_than_ref_lowers_temperature()
    {
        // h=2.1 m → −1 °C
        var t = SensorHeightCorrection.CorrectTemperature(20, 2.1, 1.1, 1);
        Assert.Equal(19, t, 6);
    }

    [Fact]
    public void Gradient_scales_correction()
    {
        var t = SensorHeightCorrection.CorrectTemperature(20, 0.1, 1.1, 2); // +2 °C
        Assert.Equal(22, t, 6);
    }

    [Fact]
    public void Humidity_recalculated_via_magnus_dew_point()
    {
        // À T plus élevé, HR baisse pour le même point de rosée.
        var (tCorr, hCorr) = SensorHeightCorrection.Correct(20, 50, 0.1, 1.1, 1);
        Assert.Equal(21, tCorr, 6);
        Assert.NotNull(hCorr);
        Assert.True(hCorr < 50);
        Assert.InRange(hCorr!.Value, 0, 100);

        // Invariance : même Td
        var td0 = SensorHeightCorrection.DewPointMagnus(20, 50);
        var td1 = SensorHeightCorrection.DewPointMagnus(tCorr, hCorr.Value);
        Assert.Equal(td0, td1, 4);
    }

    [Fact]
    public void Humidity_clamped_0_100()
    {
        // Gros écart de température vers le bas → HR monte, bornée à 100
        var (_, h) = SensorHeightCorrection.Correct(5, 95, 4.0, 1.1, 1);
        Assert.NotNull(h);
        Assert.InRange(h!.Value, 0, 100);
    }

    [Fact]
    public void Magnus_known_ballpark()
    {
        // 20 °C / 50 % → Td ≈ 9.3 °C
        var td = SensorHeightCorrection.DewPointMagnus(20, 50);
        Assert.InRange(td, 9.0, 9.5);
    }

    [Fact]
    public void Config_sensor_heights_accepts_valid_payload()
    {
        var data = JsonSerializer.SerializeToElement(new
        {
            referenceHeightM = 1.1,
            gradientCPerM = 1.0,
            heights = new Dictionary<string, double>
            {
                ["0xa4c138abc"] = 0.3,
                ["0xb"] = 1.1
            }
        });
        ConfigValidator.Validate("sensor_heights", data);
    }

    [Fact]
    public void Config_sensor_heights_rejects_bad_height()
    {
        var data = JsonSerializer.SerializeToElement(new
        {
            referenceHeightM = 1.1,
            gradientCPerM = 1.0,
            heights = new Dictionary<string, double> { ["x"] = 99 }
        });
        Assert.Throws<ArgumentException>(() => ConfigValidator.Validate("sensor_heights", data));
    }
}
