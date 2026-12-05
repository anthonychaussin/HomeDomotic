using System.Text.Json;
namespace HomeDomotic.Domain;

public record RuntimeFact(string Key, JsonElement Value, DateTimeOffset UpdatedAt);

