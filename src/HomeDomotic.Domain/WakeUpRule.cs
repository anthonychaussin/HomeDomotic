using System.Globalization;
using System.Text.Json;

namespace HomeDomotic.Domain;

/// <summary>
/// Réglages du réveil, lus dans la configuration <c>settings</c> :
/// <c>"wakeUp": { "from": "05:00", "to": "18:00", "minNightMinutes": 120 }</c>. Un champ absent garde sa valeur par défaut.
/// </summary>
/// <param name="MinimumNight">Après « Bonne nuit », le temps de ranger et de se coucher.</param>
public sealed record WakeUpSettings(TimeOnly From, TimeOnly To, TimeSpan MinimumNight)
{
    public const string Key = "wakeUp";
    public const int MaximumNightMinutes = 720;
    public static readonly WakeUpSettings Default = new(new(5, 0), new(18, 0), TimeSpan.FromMinutes(120));

    /// <exception cref="ArgumentException">Réglage présent mais invalide.</exception>
    public static WakeUpSettings Parse(JsonElement? settings)
    {
        if (settings is not { ValueKind: JsonValueKind.Object } data || !data.TryGetProperty(Key, out var wake)) return Default;
        if (wake.ValueKind != JsonValueKind.Object) throw new ArgumentException("Réglages du réveil invalides.");
        var from = Time(wake, "from", Default.From);
        var to = Time(wake, "to", Default.To);
        if (from >= to) throw new ArgumentException("Réveil : l’heure de début doit précéder l’heure de fin.");
        var minutes = (int)Default.MinimumNight.TotalMinutes;
        if (wake.TryGetProperty("minNightMinutes", out var min) &&
            (min.ValueKind != JsonValueKind.Number || !min.TryGetInt32(out minutes) || minutes is < 0 or > MaximumNightMinutes))
            throw new ArgumentException("Réveil : délai après « Bonne nuit » hors plage (0–720 min).");
        return new(from, to, TimeSpan.FromMinutes(minutes));
    }

    private static TimeOnly Time(JsonElement wake, string name, TimeOnly fallback)
    {
        if (!wake.TryGetProperty(name, out var value)) return fallback;
        return value.ValueKind == JsonValueKind.String &&
               TimeOnly.TryParseExact(value.GetString(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time : throw new ArgumentException("Réveil : heure invalide (HH:mm).");
    }
}

/// <summary>
/// Fin automatique du mode nuit quand l’occupant se lève, quel que soit le jour. Deux preuves seulement :
/// un volet qui s’ouvre, ou un détecteur de mouvement (pas un radar) hors de la chambre.
/// Les radars se déclenchent seuls la nuit, et un passage aux toilettes n’est pas un réveil.
/// </summary>
public static class WakeUpRule
{
    public static bool CanEnd(CurrentRoomTracker.Snapshot night, DateTimeOffset at, TimeOnly localTime, WakeUpSettings settings) =>
        night.NightHold && localTime >= settings.From && localTime < settings.To &&
        !(at - night.NightSince < settings.MinimumNight);

    public static bool ShutterOpened(JsonElement previous, JsonElement current) =>
        CoverSemantics.ToOpenPercent(previous) is not null &&
        !CoverSemantics.LetsDaylightIn(previous) && CoverSemantics.LetsDaylightIn(current);
}
