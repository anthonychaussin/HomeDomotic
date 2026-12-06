namespace HomeDomotic.Domain;

/// <summary>Échantillon brut (metric_events) pour lecture minute / interpolation.</summary>
public record MetricEventRow(string DeviceId, string Property, double? NumericValue, DateTimeOffset RecordedAt);

/// <summary>Page d’événements + indicateurs de complétude (troncature éventuelle).</summary>
public record MetricEventsPage(
    IReadOnlyList<MetricEventRow> Events,
    IReadOnlyList<string> Truncated,
    IReadOnlyDictionary<string, int> Counts);
