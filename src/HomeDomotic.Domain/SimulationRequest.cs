using System.Text.Json;
namespace HomeDomotic.Domain;

public record SimulationRequest(JsonElement Scenario, AutomationEvent Event);

