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
        Assert.False(ClimatePolicy.HidesFromHealth(doc, "0xabc"));
    }

    [Fact]
    public void HideFromHealth_flag()
    {
        var doc = ClimatePolicy.Parse(JsonSerializer.SerializeToElement(new
        {
            ignoreTemperatureHumidity = new Dictionary<string, object>
            {
                ["0xetalon"] = new
                {
                    since = "2026-12-07T21:00:00Z",
                    properties = new[] { "temperature", "humidity" },
                    note = "TH Mobile",
                    hideFromHealth = true
                }
            }
        }));
        Assert.True(ClimatePolicy.HidesFromHealth(doc, "0xetalon"));
        Assert.False(ClimatePolicy.HidesFromHealth(doc, "0xabc"));
        Assert.True(ClimatePolicy.IgnoresLive(doc, "0xetalon", "temperature"));
    }

    [Fact]
    public void Until_lifts_exclusion_after_window()
    {
        var doc = ClimatePolicy.Parse(JsonSerializer.SerializeToElement(new
        {
            ignoreTemperatureHumidity = new Dictionary<string, object>
            {
                ["0xabc"] = new
                {
                    since = "2026-12-07T19:36:00Z",
                    until = "2026-12-07T21:30:00Z",
                    properties = new[] { "temperature", "humidity" },
                    note = "fenêtre temporaire"
                }
            }
        }));
        Assert.True(ClimatePolicy.Ignores(doc, "0xabc", "temperature", DateTimeOffset.Parse("2026-12-07T20:00:00Z")));
        Assert.False(ClimatePolicy.Ignores(doc, "0xabc", "temperature", DateTimeOffset.Parse("2026-12-07T21:30:00Z")));
        Assert.False(ClimatePolicy.Ignores(doc, "0xabc", "temperature", DateTimeOffset.Parse("2026-12-07T22:00:00Z")));
        Assert.False(ClimatePolicy.Ignores(doc, "0xabc", "temperature", DateTimeOffset.Parse("2026-12-07T19:00:00Z")));
    }
}
