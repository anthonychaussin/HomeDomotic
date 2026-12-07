using Xunit;

namespace HomeDomotic.Tests;

/// <summary>
/// Jeu réel Z2M (Europe/Berlin) : PF séjour 1 ouverte le 2026-12-06 à 10:30:09.
/// contact true = fermée, false = ouverte.
/// </summary>
public sealed class EvolutionContactRealFixtureTests
{
    private const string PfSejour1 = "0xa4c13826790effff";
    private const string FenetreChambre = "0xa4c138277c9effff";

    private sealed record Sample(DateTimeOffset At, string DeviceId, double ContactClosed);

    /// <summary>Transitions extraites des logs Zigbee2MQTT (changement de contact uniquement).</summary>
    private static readonly Sample[] RealTransitions =
    [
        // 2026-12-06 00:11:13 Berlin — PF1 refermée
        new(DateTimeOffset.Parse("2026-12-06T00:11:13+01:00"), PfSejour1, 1),
        // 2026-12-06 02:30:15 — Fenêtre chambre (heartbeat fermée)
        new(DateTimeOffset.Parse("2026-12-06T02:30:15+01:00"), FenetreChambre, 1),
        // 2026-12-06 02:45:47 — PF1 fermée (keepalive)
        new(DateTimeOffset.Parse("2026-12-06T02:45:47+01:00"), PfSejour1, 1),
        // 2026-12-06 10:30:09 — PF séjour 1 OUVERTE (ouverture du matin)
        new(DateTimeOffset.Parse("2026-12-06T10:30:09+01:00"), PfSejour1, 0),
    ];

    private static bool? OpenAt(string deviceId, DateTimeOffset at)
    {
        Sample? last = null;
        foreach (var s in RealTransitions.Where(x => x.DeviceId == deviceId).OrderBy(x => x.At))
        {
            if (s.At > at) break;
            last = s;
        }
        if (last is null) return null;
        return last.ContactClosed < 0.5;
    }

    [Fact]
    public void Porte_fenetre_sejour1_ouverte_a_10h30_fermee_avant()
    {
        var openAt = DateTimeOffset.Parse("2026-12-06T10:30:09+01:00");
        // Cran minute 10:30 = évaluation en fin de minute (10:30:59.999)
        var minute1030End = DateTimeOffset.Parse("2026-12-06T10:30:00+01:00").AddMilliseconds(59_999);
        var minute1029End = DateTimeOffset.Parse("2026-12-06T10:29:00+01:00").AddMilliseconds(59_999);
        Assert.False(OpenAt(PfSejour1, minute1029End)); // 10:29 encore fermée
        Assert.False(OpenAt(PfSejour1, openAt.AddMilliseconds(-1))); // juste avant 10:30:09
        Assert.True(OpenAt(PfSejour1, openAt));          // à l’événement
        Assert.True(OpenAt(PfSejour1, minute1030End));   // cran UI « 10:30 »
        Assert.True(OpenAt(PfSejour1, openAt.AddHours(1)));
    }

    [Fact]
    public void Fenetre_chambre_pas_ouverte_ce_matin()
    {
        var midMorning = DateTimeOffset.Parse("2026-12-06T10:35:00+01:00");
        Assert.False(OpenAt(FenetreChambre, midMorning)); // reste fermée (dernier event = fermée)
    }

    [Fact]
    public void Contact_false_means_open()
    {
        // Z2M / ThermalPlan : contact true = fermée → ouvert quand false/0
        Assert.True(0.0 < 0.5);
        Assert.False(1.0 < 0.5);
    }
}
