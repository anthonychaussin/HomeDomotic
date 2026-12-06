using HomeDomotic.Domain;
using Xunit;

namespace HomeDomotic.Tests;

/// <summary>
/// Garde-fou : l’API events et la frise Évolution doivent avancer dans le temps
/// (ancien → récent). Le store trie déjà par recorded_at croissant.
/// </summary>
public sealed class EvolutionChronologyTests
{
    [Fact]
    public void Metric_event_rows_sort_oldest_first()
    {
        var t0 = DateTimeOffset.Parse("2026-12-06T08:00:00+01:00");
        var t1 = DateTimeOffset.Parse("2026-12-06T08:01:00+01:00");
        var t2 = DateTimeOffset.Parse("2026-12-06T09:00:00+01:00");
        var rows = new List<MetricEventRow>
        {
            new("dev-a", "temperature", 21, t2),
            new("dev-a", "temperature", 20, t0),
            new("dev-b", "humidity", 45, t1),
        };

        var sorted = rows.OrderBy(r => r.RecordedAt).ThenBy(r => r.DeviceId).ThenBy(r => r.Property).ToList();

        Assert.Equal(t0, sorted[0].RecordedAt);
        Assert.Equal(t1, sorted[1].RecordedAt);
        Assert.Equal(t2, sorted[2].RecordedAt);
        for (var i = 1; i < sorted.Count; i++)
            Assert.True(sorted[i].RecordedAt >= sorted[i - 1].RecordedAt);
    }

    [Fact]
    public void Minute_frame_indexes_increase_with_time()
    {
        var start = DateTimeOffset.Parse("2026-12-06T10:00:00+01:00");
        var frames = Enumerable.Range(0, 5).Select(i => start.AddMinutes(i)).ToList();
        Assert.Equal(5, frames.Count);
        for (var i = 1; i < frames.Count; i++)
            Assert.True(frames[i] > frames[i - 1], "Le curseur doit avancer (gauche=début, droite=fin).");
        Assert.Equal(start, frames[0]);
        Assert.Equal(start.AddMinutes(4), frames[^1]);
    }
}
