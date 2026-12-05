namespace HomeDomotic.Domain;

public record Device(string Id, string Name, string State, DateTimeOffset UpdatedAt,
    string Availability = "unknown", bool StateFresh = true, bool PowerProbablyCut = false,
    IReadOnlyList<DeviceCapability>? Capabilities = null,
    string? IeeeAddress = null,
    string? MqttName = null,
    string? DiscoveredTypeId = null,
    bool NeedsReview = false);

