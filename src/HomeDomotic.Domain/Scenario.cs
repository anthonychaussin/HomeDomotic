using System.Text.Json;
namespace HomeDomotic.Domain;

public record Scenario(Guid Id, string Name, string TriggerDeviceId, string TriggerProperty, JsonElement TriggerValue, string ActionDeviceId, string ActionProperty, JsonElement ActionValue, string TriggerOperator);

