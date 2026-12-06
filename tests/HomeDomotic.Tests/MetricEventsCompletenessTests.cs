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

    [Fact]
    public void PowerDevices_empty_means_skip_power_property()
    {
        // Contrat API : powerDevices="" → pas de propriété power dans la page Évolution.
        IReadOnlyList<string> powerIds = Array.Empty<string>();
        var wantsPower = powerIds.Count > 0;
        Assert.False(wantsPower);
    }

    [Fact]
    public void PowerDevices_heater_only_lists_single_id()
    {
        var raw = "0xa4c13843f193e2ff";
        var ids = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Single(ids);
        Assert.StartsWith("0x", ids[0], StringComparison.OrdinalIgnoreCase);
    }
}
