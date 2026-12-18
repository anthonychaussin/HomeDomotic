namespace HomeDomotic.Domain;

/// <summary>
/// « Maison scellée » : on ne peut être sorti que par la porte d’entrée.
/// Tant que la porte ne s’est pas ouverte après la dernière présence intérieure,
/// l’occupant est forcément dedans (même immobile, même téléphone hors Wi‑Fi,
/// même PC allumé seul après une coupure de courant).
/// </summary>
public static class HomeAwayRule
{
    /// <summary>Le radar de l’Entrée peut encore voir l’occupant qui referme la porte derrière lui.</summary>
    public static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(90);

    /// <summary>Silence intérieur requis après l’ouverture de la porte avant de déclarer absent.</summary>
    public static readonly TimeSpan QuietAfterDoor = TimeSpan.FromMinutes(10);

    public sealed record Decision(bool Allowed, string Reason);

    public static Decision Evaluate(
        DateTimeOffset now,
        DateTimeOffset? lastEntryDoorOpenAt,
        DateTimeOffset? lastInteriorPresenceAt,
        bool interiorPresenceLive)
    {
        if (lastEntryDoorOpenAt is not { } door)
            return new(false, "porte d’entrée jamais vue ouverte — occupant à l’intérieur");
        if (interiorPresenceLive)
            return new(false, "un capteur de présence intérieur voit encore quelqu’un");
        if (lastInteriorPresenceAt is { } presence && presence > door + ExitGrace)
            return new(false, "présence intérieure après la dernière ouverture de porte — occupant à l’intérieur");
        if (now - door < QuietAfterDoor)
            return new(false, "porte ouverte récemment — attente du silence intérieur");
        return new(true, "porte ouverte puis aucune présence intérieure");
    }
}
