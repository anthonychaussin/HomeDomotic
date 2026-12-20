using System.Text.Json;

namespace HomeDomotic.Domain;

/// <summary>
/// Fin automatique du mode nuit quand l’occupant se lève, quel que soit le jour. Deux preuves seulement :
/// un volet qui s’ouvre, ou un détecteur de mouvement (pas un radar) hors de la chambre.
/// Les radars se déclenchent seuls la nuit, et un passage aux toilettes n’est pas un réveil.
/// </summary>
public static class WakeUpRule
{
    public static readonly TimeOnly MorningStart = new(5, 0);
    public static readonly TimeOnly MorningEnd = new(18, 0);

    /// <summary>Après « Bonne nuit », le temps de ranger et de se coucher.</summary>
    public static readonly TimeSpan MinimumNight = TimeSpan.FromHours(2);

    public static bool CanEnd(CurrentRoomTracker.Snapshot night, DateTimeOffset at, TimeOnly localTime) =>
        night.NightHold && localTime >= MorningStart && localTime < MorningEnd &&
        !(at - night.NightSince < MinimumNight);

    public static bool ShutterOpened(JsonElement previous, JsonElement current) =>
        CoverSemantics.ToOpenPercent(previous) is not null &&
        !CoverSemantics.LetsDaylightIn(previous) && CoverSemantics.LetsDaylightIn(current);
}
