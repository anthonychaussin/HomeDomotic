using System.Text.Json;
namespace HomeDomotic.Domain;

public record MetricEvent(string Property, JsonElement Value, DateTimeOffset RecordedAt);
