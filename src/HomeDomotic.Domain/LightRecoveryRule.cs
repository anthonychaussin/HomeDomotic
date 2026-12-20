using System.Text.Json;

namespace HomeDomotic.Domain;

/// <summary>Règles de la reprise des lampes après une coupure de courant.</summary>
public static class LightRecoveryRule
{
    /// <summary>Durée pendant laquelle le serveur tente la reprise après son lancement.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    /// <summary>Au-delà, le serveur a été relancé seul (mise à jour) : les lampes n’ont pas été coupées.</summary>
    public static bool FollowsPiRestart(TimeSpan uptimeAtStart) => uptimeAtStart < TimeSpan.FromMinutes(15);

    /// <summary>
    /// Vrai si un ordre a été donné depuis le redémarrage. Un allumage signalé par l’ampoule (« device »)
    /// ne compte pas : au retour du courant, toutes s’allument d’elles-mêmes.
    /// </summary>
    public static bool Superseded(JsonElement? intent, string? issuedBeforeRestart)
    {
        if (intent is not { } current) return false;
        if (current.TryGetProperty("source", out var source) && source.ValueEquals("device")) return false;
        return current.GetProperty("issued").GetString() != issuedBeforeRestart;
    }
}
