using System.Text.Json;

namespace HomeDomotic.Domain;

/// <summary>
/// Offsets T/HR par capteur (config), appliqués en entrée des calculs
/// sans réécrire les mesures brutes en base.
/// </summary>
public static class SensorOffsets
{
    public const string ConfigKind = "sensor_offsets";

    public sealed record Offset(double? TemperatureC, double? HumidityPercent, string? Note);

    public sealed record Document(IReadOnlyDictionary<string, Offset> ByDevice);

    public static Document Empty { get; } = new(new Dictionary<string, Offset>(StringComparer.Ordinal));

    public static Document Parse(JsonElement data)
    {
        var map = new Dictionary<string, Offset>(StringComparer.Ordinal);
        if (!data.TryGetProperty("offsets", out var offsets) || offsets.ValueKind != JsonValueKind.Object)
            return new Document(map);
        foreach (var prop in offsets.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(prop.Name) || prop.Value.ValueKind != JsonValueKind.Object) continue;
            double? t = null;
            double? h = null;
            if (prop.Value.TryGetProperty("temperatureC", out var tEl) && tEl.ValueKind == JsonValueKind.Number)
                t = tEl.GetDouble();
            if (prop.Value.TryGetProperty("humidityPercent", out var hEl) && hEl.ValueKind == JsonValueKind.Number)
                h = hEl.GetDouble();
            string? note = prop.Value.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String
                ? n.GetString()
                : null;
            if (t is null && h is null) continue;
            map[prop.Name] = new Offset(t, h, note);
        }
        return new Document(map);
    }

    public static double ApplyTemperature(Document doc, string deviceId, double rawTempC)
    {
        if (doc.ByDevice.TryGetValue(deviceId, out var off) && off.TemperatureC is { } dt)
            return rawTempC + dt;
        return rawTempC;
    }

    public static double ApplyHumidity(Document doc, string deviceId, double rawHumidityPercent)
    {
        if (doc.ByDevice.TryGetValue(deviceId, out var off) && off.HumidityPercent is { } dh)
            return Math.Clamp(rawHumidityPercent + dh, 0, 100);
        return rawHumidityPercent;
    }

    public static bool TryGet(Document doc, string deviceId, out Offset offset) =>
        doc.ByDevice.TryGetValue(deviceId, out offset!);
}
