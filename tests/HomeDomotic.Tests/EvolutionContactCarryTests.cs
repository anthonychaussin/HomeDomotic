using Xunit;

namespace HomeDomotic.Tests;

/// <summary>
/// Spécifie le carry contact pour Évolution : état à t = dernier événement ≤ t
/// (1/true = fermée, 0/false = ouverte). Pas d’état « live » ni d’extrapolation avant le 1er event.
/// </summary>
public sealed class EvolutionContactCarryTests
{
    private sealed record Sample(DateTimeOffset At, double Value);

    private static bool? OpenAt(IReadOnlyList<Sample> ordered, DateTimeOffset at)
    {
        Sample? last = null;
        foreach (var s in ordered)
        {
            if (s.At > at) break;
            last = s;
        }
        if (last is null) return null;
        // Z2M : 1 = fermée, 0 = ouverte
        return last.Value < 0.5;
    }

    [Fact]
    public void Contact_open_only_after_open_event_until_close()
    {
        var t0 = DateTimeOffset.Parse("2026-12-06T06:00:00+01:00");
        var samples = new List<Sample>
        {
            new(t0.AddHours(-2), 1),   // fermée avant la fenêtre
            new(t0.AddHours(2), 0),    // ouverte ce matin 08:00
            new(t0.AddHours(5), 1),    // refermée 11:00
        };

        Assert.False(OpenAt(samples, t0));                 // 06:00 encore fermée (seed)
        Assert.False(OpenAt(samples, t0.AddHours(1)));     // 07:00 fermée
        Assert.True(OpenAt(samples, t0.AddHours(2)));      // 08:00 ouverte
        Assert.True(OpenAt(samples, t0.AddHours(3)));      // 09:00 toujours ouverte
        Assert.False(OpenAt(samples, t0.AddHours(5)));     // 11:00 fermée
        Assert.False(OpenAt(samples, t0.AddHours(8)));     // après : fermée
    }

    [Fact]
    public void Contact_unknown_before_any_event()
    {
        var t0 = DateTimeOffset.Parse("2026-12-06T08:00:00+01:00");
        var samples = new List<Sample> { new(t0.AddHours(1), 0) };
        Assert.Null(OpenAt(samples, t0));                  // avant le 1er event : inconnu (pas « ouverte »)
        Assert.True(OpenAt(samples, t0.AddHours(1)));
    }

    [Fact]
    public void Heater_active_only_above_power_threshold()
    {
        const double threshold = 25;
        static bool Active(double? power) => power is > threshold;
        Assert.False(Active(0));
        Assert.False(Active(5));
        Assert.False(Active(null));
        Assert.True(Active(40));
        Assert.True(Active(1200));
    }
}
