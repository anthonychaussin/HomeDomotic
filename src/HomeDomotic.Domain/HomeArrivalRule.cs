namespace HomeDomotic.Domain;

/// <summary>
/// Retour au foyer détecté par la porte d’entrée, sans téléphone :
/// la maison est déclarée vide (<see cref="HomeAwayRule"/>), donc la prochaine
/// ouverture de la porte d’entrée est forcément quelqu’un qui rentre.
/// </summary>
public static class HomeArrivalRule
{
    public const string EventKind = "home.arrival";
    public const string FactKey = "home-arrival";

    /// <summary>Durée pendant laquelle le parcours « Retour » reste valable après l’ouverture.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(30);

    public static bool DoorOpeningIsArrival(bool homeAway) => homeAway;

    /// <summary>L’arrivée en cours à l’instant <paramref name="at"/>, ou null si aucune / expirée.</summary>
    public static DateTimeOffset? Current(DateTimeOffset? arrivalAt, DateTimeOffset at)
    {
        if (arrivalAt is not { } arrival) return null;
        if (arrival > at.AddSeconds(1)) return null;
        return at - arrival <= Window ? arrival : null;
    }
}
