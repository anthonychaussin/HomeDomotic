using System.Text.Json;
namespace HomeDomotic.Domain;

public record ConfigInput(string Kind, JsonElement Data);

