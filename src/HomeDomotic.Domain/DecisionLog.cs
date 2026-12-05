namespace HomeDomotic.Domain;

/// <summary>Entrée du journal « pourquoi » (ouvertures, blocages, scénarios).</summary>
public record DecisionLog(
    long Id,
    DateTimeOffset At,
    string Kind,
    string Subject,
    string Outcome,
    string Reason,
    string? Details);
