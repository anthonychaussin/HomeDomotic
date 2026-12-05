using System.Text.Json;
namespace HomeDomotic.Domain;

public record ActionRequest(string DeviceId, string Property, JsonElement Value);

