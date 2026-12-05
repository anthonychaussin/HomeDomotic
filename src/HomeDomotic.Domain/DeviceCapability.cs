namespace HomeDomotic.Domain;

/// <param name="Endpoint">Canal / endpoint Z2M (ex. <c>l1</c>, <c>l2</c>) si la propriété est scopée.</param>
public sealed record DeviceCapability(string Property, string Type, bool CanRead, bool CanWrite,
    double? Minimum = null, double? Maximum = null, double? Step = null,
    string? Unit = null, IReadOnlyList<string>? Values = null, string? Endpoint = null);
