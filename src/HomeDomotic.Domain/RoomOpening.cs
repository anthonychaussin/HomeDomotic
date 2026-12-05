using System.Text.Json;

namespace HomeDomotic.Domain;

public sealed record RoomOpening(string Kind, int AzimuthDegrees, double X, double Y)
{
    public static RoomOpening Parse(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("kind", out var kindValue) || kindValue.ValueKind != JsonValueKind.String ||
            kindValue.GetString() is not ("window" or "door_window") ||
            !data.TryGetProperty("azimuthDegrees", out var azimuthValue) || azimuthValue.ValueKind != JsonValueKind.Number ||
            !azimuthValue.TryGetInt32(out var azimuth) || azimuth is < 0 or >= 360 ||
            !data.TryGetProperty("position", out var point) || point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 2 ||
            point[0].ValueKind != JsonValueKind.Number || point[1].ValueKind != JsonValueKind.Number)
            throw new ArgumentException("Ouverture de pièce invalide.");

        var x = point[0].GetDouble(); var y = point[1].GetDouble();
        if (!double.IsFinite(x) || !double.IsFinite(y) || x is < 0 or > 100 || y is < 0 or > 80.2)
            throw new ArgumentException("Position d'ouverture invalide.");
        return new RoomOpening(kindValue.GetString()!, azimuth, x, y);
    }
}
