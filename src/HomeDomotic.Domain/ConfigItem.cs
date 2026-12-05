using System.Text.Json;
namespace HomeDomotic.Domain;

public record ConfigItem(Guid Id, string Kind, JsonElement Data, DateTimeOffset EditedAt, bool Deleted, string Origin);

