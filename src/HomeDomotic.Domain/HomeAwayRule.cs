namespace HomeDomotic.Domain;

/// <summary>
/// « Maison scellée » : on ne peut être sorti que par la porte d’entrée.
/// Tant que la porte ne s’est pas ouverte après la dernière présence intérieure,
/// l’occupant est forcément dedans, même immobile. Aucun téléphone n’intervient.
/// </summary>
public static class HomeAwayRule
{
    /// <summary>Publié une fois par sortie, quand la maison est déclarée vide.</summary>
    public const string DepartureEventKind = "home.departure";

    /// <summary>Le radar de l’Entrée peut encore voir l’occupant qui referme la porte derrière lui.</summary>
    public static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(90);

    /// <summary>Les radars restent « occupés » jusqu’à deux minutes après le départ ; au-delà, quelqu’un est resté.</summary>
    public static readonly TimeSpan ClearGrace = TimeSpan.FromMinutes(3);

    /// <summary>Silence intérieur requis après l’ouverture de la porte avant de déclarer absent.</summary>
    public static readonly TimeSpan QuietAfterDoor = TimeSpan.FromMinutes(15);

    /// <param name="LastEntryDoorOpenAt">Dernière ouverture de la porte d’entrée.</param>
    /// <param name="LastRisingAt">Dernier passage d’un capteur intérieur à « occupé ».</param>
    /// <param name="LastClearedAt">Dernier retour d’un capteur intérieur à « libre ».</param>
    /// <param name="LastMotionAt">Dernière détection d’un détecteur de mouvement (pas un radar).</param>
    /// <param name="AwayAt">Dernière déclaration d’absence.</param>
    public sealed record Facts(
        DateTimeOffset? LastEntryDoorOpenAt,
        DateTimeOffset? LastRisingAt = null,
        DateTimeOffset? LastClearedAt = null,
        DateTimeOffset? LastMotionAt = null,
        DateTimeOffset? AwayAt = null,
        bool PresenceLive = false,
        bool SensorsAvailable = true);

    public sealed record Decision(bool Allowed, string Reason);

    public static Decision Evaluate(DateTimeOffset now, Facts f)
    {
        if (f.LastEntryDoorOpenAt is not { } door)
            return new(false, "porte d’entrée jamais vue ouverte — occupant à l’intérieur");
        if (!f.SensorsAvailable)
            return new(false, "aucun capteur de présence intérieur joignable");
        if (f.PresenceLive)
            return new(false, "un capteur de présence intérieur voit encore quelqu’un");
        if (now - door < QuietAfterDoor)
            return new(false, "porte ouverte récemment — attente du silence intérieur");

        // Absence déjà constatée et porte restée fermée : personne n’a pu entrer. Un radar qui se
        // déclenche seul ne fait que la suspendre ; un détecteur de mouvement, lui, prouve une présence.
        if (f.AwayAt is { } away && away > door)
        {
            if (f.LastMotionAt > away)
                return new(false, "mouvement détecté sans ouverture de porte — occupant à l’intérieur");
            if (now - f.LastRisingAt < QuietAfterDoor || now - f.LastClearedAt < QuietAfterDoor)
                return new(false, "radar déclenché récemment — attente du silence intérieur");
            return new(true, "porte restée fermée depuis le départ — déclenchement isolé d’un radar ignoré");
        }

        if (f.LastRisingAt > door + ExitGrace || f.LastClearedAt > door + ClearGrace)
            return new(false, "présence intérieure après la dernière ouverture de porte — occupant à l’intérieur");
        return new(true, "porte ouverte puis aucune présence intérieure");
    }
}
