using System.Text.Json;

namespace HomeDomotic.Domain;

/// <summary>
/// Convention unique des volets HomeDomotic :
/// la <c>position</c> Z2M est le déploiement du rouleau (100 = totalement baissé = fermé humainement).
/// L’UI, les scénarios et le profil exposent le % d’ouverture = 100 − position rouleau.
/// Les commandes MQTT <c>OPEN</c>/<c>CLOSE</c>/<c>STOP</c> gardent le sens Z2M (ouvrir / fermer / stop).
/// </summary>
public static class CoverSemantics
{
    public static int ClampPercent(int value) => Math.Clamp(value, 0, 100);

    public static int? ToOpenPercent(double? rollerPosition)
    {
        if (rollerPosition is null || !double.IsFinite(rollerPosition.Value)) return null;
        if (rollerPosition is < 0 or > 100) return null;
        return ClampPercent(100 - (int)Math.Round(rollerPosition.Value));
    }

    public static int? ToOpenPercent(JsonElement state)
    {
        if (!state.TryGetProperty("position", out var p) || !p.TryGetDouble(out var roller))
            return null;
        return ToOpenPercent(roller);
    }

    /// <summary>Volet ouvert à plus de 20 % : inutile d’allumer la pièce en y entrant.</summary>
    public static bool LetsDaylightIn(JsonElement state) => ToOpenPercent(state) > 20;

    public static int ToRollerPosition(int openPercent) => ClampPercent(100 - ClampPercent(openPercent));

    /// <summary>État logique dérivé du rouleau (ignore le <c>state</c> Z2M souvent incohérent).</summary>
    public static string? StateFromRoller(int? rollerPosition) => rollerPosition switch
    {
        null => null,
        0 => "OPEN",
        100 => "CLOSE",
        _ => "PARTIAL"
    };

    public static string? StateFromOpenPercent(int? openPercent) => openPercent switch
    {
        null => null,
        100 => "OPEN",
        0 => "CLOSE",
        _ => "PARTIAL"
    };

    public static string Label(string? coverState) => coverState switch
    {
        "OPEN" => "Ouvert",
        "CLOSE" => "Fermé",
        "PARTIAL" => "Partiellement ouvert",
        "OPENING" => "Ouverture en cours",
        "CLOSING" => "Fermeture en cours",
        _ => string.IsNullOrWhiteSpace(coverState) ? "Volet" : coverState
    };

    public static bool IsMostlyClosed(int? openPercent, string? coverState) =>
        coverState == "CLOSE" || (openPercent is not null && openPercent <= 10);

    public static bool IsMostlyOpen(int? openPercent, string? coverState) =>
        coverState == "OPEN" || (openPercent is not null && openPercent >= 90);

    public static bool TryReadRoller(JsonElement state, out int roller)
    {
        roller = 0;
        if (!state.TryGetProperty("position", out var p) || !p.TryGetDouble(out var v)) return false;
        if (v is < 0 or > 100 || !double.IsFinite(v)) return false;
        roller = (int)Math.Round(v);
        return true;
    }
}
