using System.Text.Json;
namespace HomeDomotic.Domain;

public record StateChange(JsonElement Previous, JsonElement Current, bool ReportedLightOn = false);

