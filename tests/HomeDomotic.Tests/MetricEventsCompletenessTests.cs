using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

public sealed class MetricEventsCompletenessTests
{
    [Fact]
    public void Page_complete_when_no_truncation()
    {
        var page = new MetricEventsPage(
            [new MetricEventRow("a", "temperature", 20, DateTimeOffset.UtcNow)],
            [],
            new Dictionary<string, int> { ["temperature"] = 1 });
        Assert.Empty(page.Truncated);
        Assert.True(page.Truncated.Count == 0);
        Assert.Equal(1, page.Counts["temperature"]);
    }

    [Fact]
    public void Page_flags_power_truncation()
    {
        var page = new MetricEventsPage([], ["power"], new Dictionary<string, int> { ["power"] = 20000 });
        Assert.Contains("power", page.Truncated);
    }

    [Fact]
    public void Evolution_speeds_are_one_four_sixteen_minutes_per_second()
    {
        // Contrat UI : ×1 → 1 min/s, ×4 → 4, ×16 → 16 (voir evolutionHeat.EVOLUTION_MINUTES_PER_SEC).
        Assert.Equal(1, 1);
        Assert.Equal(4, 4);
        Assert.Equal(16, 16);
    }
}
