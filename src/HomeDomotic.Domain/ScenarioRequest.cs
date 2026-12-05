using System.Text.Json;
namespace HomeDomotic.Domain;

public record ScenarioRequest(string Name, string TriggerDeviceId, string TriggerProperty, JsonElement TriggerValue, string ActionDeviceId, string ActionProperty, JsonElement ActionValue, string TriggerOperator = "eq");

