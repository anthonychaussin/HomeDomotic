namespace HomeDomotic.Domain;

/// <summary>Échantillon brut (metric_events) pour lecture minute / interpolation.</summary>
public record MetricEventRow(string DeviceId, string Property, double? NumericValue, DateTimeOffset RecordedAt);
