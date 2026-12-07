using System.Text.Json;
using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class SensorOffsetsTests
{
    private static SensorOffsets.Document Doc() =>
        SensorOffsets.Parse(JsonSerializer.SerializeToElement(new
        {
            offsets = new Dictionary<string, object>
            {
                ["0xabc"] = new { temperatureC = -0.4, note = "provisoire" },
                ["0xhum"] = new { humidityPercent = -5.0 }
            }
        }));

    [Fact]
    public void ApplyTemperature_offset()
    {
        var doc = Doc();
        Assert.Equal(22.0, SensorOffsets.ApplyTemperature(doc, "0xabc", 22.4), 3);
        Assert.Equal(22.4, SensorOffsets.ApplyTemperature(doc, "0xother", 22.4), 3);
    }

    [Fact]
    public void ApplyHumidity_offset_clamped()
    {
        var doc = Doc();
        Assert.Equal(30.0, SensorOffsets.ApplyHumidity(doc, "0xhum", 35.0), 3);
        Assert.Equal(35.0, SensorOffsets.ApplyHumidity(doc, "0xabc", 35.0), 3);
    }
}
