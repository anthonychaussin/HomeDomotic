namespace HomeDomotic.Domain;

public record MetricHour(string DeviceId, string Property, DateTimeOffset BucketStart, long ChangeCount, double? MinValue, double? MaxValue, double? LastValue, long ActivationCount, DateTimeOffset UpdatedAt);

