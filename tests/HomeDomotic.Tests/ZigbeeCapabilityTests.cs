using System.Text.Json;
using HomeDomotic.Infrastructure;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class ZigbeeCapabilityTests
{
    [Fact]
    public void ExposesOnlyWritableCapabilitiesForControls()
    {
        using var document = JsonDocument.Parse("""
            {"definition":{"exposes":[{"type":"light","features":[
              {"type":"binary","property":"state","access":7,"value_on":"ON","value_off":"OFF"},
              {"type":"numeric","property":"brightness","access":7,"value_min":0,"value_max":254},
              {"type":"numeric","property":"temperature","access":1,"unit":"°C"}]}]}}
            """);
        var capabilities = ZigbeeCapabilityMapper.Parse(document.RootElement);
        Assert.Equal(3, capabilities.Count);
        Assert.True(capabilities.Single(c => c.Property == "state").CanWrite);
        Assert.Equal(254, capabilities.Single(c => c.Property == "brightness").Maximum);
        Assert.False(capabilities.Single(c => c.Property == "temperature").CanWrite);
    }
}
