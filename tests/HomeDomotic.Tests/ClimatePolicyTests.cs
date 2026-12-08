using System.Text.Json;
using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class ClimatePolicyTests
{
    private static ClimatePolicy.Document Doc(string since) =>
        ClimatePolicy.Parse(JsonSerializer.SerializeToElement(new
        {
            ignoreTemperatureHumidity = new Dictionary<string, object>
            {
                ["0xabc"] = new { since, properties = new[] { "temperature", "humidity" }, note = "4en1" }
            }
        }));

    [Fact]
    public void Ignores_after_cutoff_only()
    {
        var doc = Doc("2026-12-07T19:36:00Z");
        Assert.False(ClimatePolicy.Ignores(doc, "0xabc", "temperature", DateTimeOffset.Parse("2026-12-07T19:35:59Z")));
        Assert.True(ClimatePolicy.Ignores(doc, "0xabc", "temperature", DateTimeOffset.Parse("2026-12-07T19:36:00Z")));
        Assert.True(ClimatePolicy.Ignores(doc, "0xabc", "humidity", DateTimeOffset.Parse("2026-12-07T20:00:00Z")));
        Assert.False(ClimatePolicy.Ignores(doc, "0xabc", "illuminance", DateTimeOffset.Parse("2026-12-07T20:00:00Z")));
        Assert.False(ClimatePolicy.Ignores(doc, "0xother", "temperature", DateTimeOffset.Parse("2026-12-07T20:00:00Z")));
    }

    [Fact]
    public void Ignores_stops_at_until()
    {
        var doc = ClimatePolicy.Parse(JsonSerializer.SerializeToElement(new
        {
            ignoreTemperatureHumidity = new Dictionary<string, object>
            {
                ["0xabc"] = new
                {
                    since = "2026-12-07T19:36:00Z",
                    until = "2026-12-07T21:31:53Z",
                    properties = new[] { "temperature", "humidity" }
                }
            }
        }));
        Assert.True(ClimatePolicy.Ignores(doc, "0xabc", "temperature", DateTimeOffset.Parse("2026-12-07T20:00:00Z")));
        Assert.False(ClimatePolicy.Ignores(doc, "0xabc", "temperature", DateTimeOffset.Parse("2026-12-07T21:31:53Z")));
        Assert.False(ClimatePolicy.Ignores(doc, "0xabc", "temperature", DateTimeOffset.Parse("2026-12-08T22:00:00Z")));
    }
}
