using System.Text.Json;

namespace HomeDomotic.Domain;

/// <summary>
/// Politique climatique réversible : certains capteurs ne doivent plus
/// fournir température / humidité aux cartes, moyennes et scénarios,
/// tout en gardant lux / présence / etc.
/// Fenêtre d’exclusion : <c>since &lt;= at &lt; until</c> (si <c>until</c> absent : depuis <c>since</c> indéfiniment).
/// L’historique hors fenêtre reste utilisable ; rien n’est supprimé en DB.
/// </summary>
public static class ClimatePolicy
{
    public const string ConfigKind = "climate_policy";

    public sealed record Exclusion(
        string DeviceId,
        IReadOnlyList<string> Properties,
        DateTimeOffset Since,
        string? Note,
        bool HideFromHealth = false,
        DateTimeOffset? Until = null);

    public sealed record Document(IReadOnlyList<Exclusion> Exclusions);

    public static Document Parse(JsonElement data)
    {
        var list = new List<Exclusion>();
        if (!data.TryGetProperty("ignoreTemperatureHumidity", out var map) || map.ValueKind != JsonValueKind.Object)
            return new Document(list);
        foreach (var prop in map.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(prop.Name) || prop.Value.ValueKind != JsonValueKind.Object) continue;
            DateTimeOffset since = DateTimeOffset.MinValue;
            if (prop.Value.TryGetProperty("since", out var sinceEl))
            {
                if (sinceEl.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(sinceEl.GetString(), out var parsed))
                    since = parsed.ToUniversalTime();
            }
            DateTimeOffset? until = null;
            if (prop.Value.TryGetProperty("until", out var untilEl) &&
                untilEl.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(untilEl.GetString(), out var untilParsed))
                until = untilParsed.ToUniversalTime();
            var properties = new List<string>();
            if (prop.Value.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in props.EnumerateArray())
                {
                    var name = p.GetString();
                    if (name is "temperature" or "humidity") properties.Add(name);
                }
            }
            if (properties.Count == 0) properties.AddRange(["temperature", "humidity"]);
            string? note = prop.Value.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String
                ? n.GetString()
                : null;
            var hideFromHealth = prop.Value.TryGetProperty("hideFromHealth", out var hide) &&
                                 hide.ValueKind is JsonValueKind.True;
            list.Add(new Exclusion(prop.Name, properties, since, note, hideFromHealth, until));
        }
        return new Document(list);
    }

    public static bool Ignores(Document doc, string deviceId, string property, DateTimeOffset at)
    {
        if (property is not ("temperature" or "humidity")) return false;
        var instant = at.ToUniversalTime();
        foreach (var ex in doc.Exclusions)
        {
            if (!string.Equals(ex.DeviceId, deviceId, StringComparison.Ordinal)) continue;
            if (!ex.Properties.Contains(property, StringComparer.Ordinal)) continue;
            if (instant < ex.Since) continue;
            if (ex.Until is { } until && instant >= until) continue;
            return true;
        }
        return false;
    }

    public static bool IgnoresLive(Document doc, string deviceId, string property) =>
        Ignores(doc, deviceId, property, DateTimeOffset.UtcNow);

    /// <summary>Capteurs d’étalonnage / exclus Santé (offline, etc.) mais toujours enregistrés en DB.</summary>
    public static bool HidesFromHealth(Document doc, string deviceId)
    {
        foreach (var ex in doc.Exclusions)
        {
            if (string.Equals(ex.DeviceId, deviceId, StringComparison.Ordinal) && ex.HideFromHealth)
                return true;
        }
        return false;
    }
}
