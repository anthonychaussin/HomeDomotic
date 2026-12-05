using System.Text.Json;
namespace HomeDomotic.Domain;

public record AutomationEvent(string Kind, JsonElement Payload, string Key, DateTimeOffset At);

