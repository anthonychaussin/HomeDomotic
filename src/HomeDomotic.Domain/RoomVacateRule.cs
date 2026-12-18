namespace HomeDomotic.Domain;

/// <summary>
/// Extinction d’une pièce quittée : seulement quand plus aucun de ses capteurs de
/// présence ne voit quelqu’un, de façon continue pendant <see cref="ClearHold"/>.
/// Un faux déclenchement dans une autre pièce ne peut donc plus plonger l’occupant dans le noir.
/// </summary>
public static class RoomVacateRule
{
    public static readonly TimeSpan ClearHold = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

    public enum Action { Wait, TurnOff, Abort }

    public sealed record Verdict(Action Action, DateTimeOffset? ClearSince);

    public static Verdict Decide(bool isCurrentRoom, bool presenceLive, DateTimeOffset? clearSince, DateTimeOffset now)
    {
        if (isCurrentRoom) return new(Action.Abort, null);
        if (presenceLive) return new(Action.Wait, null);
        var since = clearSince ?? now;
        return now - since >= ClearHold ? new(Action.TurnOff, since) : new(Action.Wait, since);
    }
}
