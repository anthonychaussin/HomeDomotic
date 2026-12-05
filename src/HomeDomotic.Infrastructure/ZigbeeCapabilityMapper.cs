using System.Text.Json;
using HomeDomotic.Domain;

namespace HomeDomotic.Infrastructure;

/// <summary>
/// Parse les <c>exposes</c> Zigbee2MQTT → capacités + types d’expose de premier niveau.
/// Ne déclenche aucune commande (pas de set/get). Lecture seule du JSON inventaire.
/// </summary>
public static class ZigbeeCapabilityMapper
{
    public static IReadOnlyList<DeviceCapability> Parse(JsonElement device) =>
        ParseDetailed(device).Capabilities;

    public static ZigbeeExposeParseResult ParseDetailed(JsonElement device)
    {
        if (!device.TryGetProperty("definition", out var definition) ||
            !definition.TryGetProperty("exposes", out var exposes) || exposes.ValueKind != JsonValueKind.Array)
            return new ZigbeeExposeParseResult([], []);

        var found = new Dictionary<string, DeviceCapability>(StringComparer.Ordinal);
        var exposeTypes = new List<string>();
        foreach (var item in exposes.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (item.TryGetProperty("type", out var topType) && topType.ValueKind == JsonValueKind.String)
            {
                var t = topType.GetString();
                if (!string.IsNullOrWhiteSpace(t) && DeviceClassifier.ExplicitExposeTypes.Contains(t))
                    exposeTypes.Add(t!);
            }
            Visit(item, found, endpoint: null);
        }
        return new ZigbeeExposeParseResult(found.Values.Take(120).ToArray(), exposeTypes.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    /// <summary>Construit une entrée d’inventaire à partir d’un élément <c>bridge/devices</c> (hors Coordinator).</summary>
    public static ZigbeeInventoryEntry? TryParseInventoryEntry(JsonElement device, string? manualRole = null)
    {
        if (device.TryGetProperty("type", out var type) && type.GetString() == "Coordinator")
            return null;
        if (!device.TryGetProperty("ieee_address", out var ieeeEl) || ieeeEl.ValueKind != JsonValueKind.String)
            return null;
        var ieee = ieeeEl.GetString();
        if (string.IsNullOrWhiteSpace(ieee)) return null;
        if (!device.TryGetProperty("friendly_name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String)
            return null;
        var friendly = nameEl.GetString();
        if (string.IsNullOrWhiteSpace(friendly) || !Validation.ValidId(friendly)) return null;

        string? definitionModel = null;
        string? manufacturer = null;
        if (device.TryGetProperty("definition", out var def) && def.ValueKind == JsonValueKind.Object)
        {
            if (def.TryGetProperty("model", out var defModel) && defModel.ValueKind == JsonValueKind.String)
                definitionModel = defModel.GetString();
            if (def.TryGetProperty("vendor", out var vendor) && vendor.ValueKind == JsonValueKind.String)
                manufacturer = vendor.GetString();
        }
        if (string.IsNullOrWhiteSpace(manufacturer) &&
            device.TryGetProperty("manufacturer", out var mfr) && mfr.ValueKind == JsonValueKind.String)
            manufacturer = mfr.GetString();

        // model_id / modelID (selon versions Z2M)
        string? modelId = null;
        if (device.TryGetProperty("model_id", out var mid) && mid.ValueKind == JsonValueKind.String)
            modelId = mid.GetString()?.TrimEnd('\0');
        else if (device.TryGetProperty("modelID", out var mid2) && mid2.ValueKind == JsonValueKind.String)
            modelId = mid2.GetString()?.TrimEnd('\0');

        var identity = new ZigbeeModelIdentity(definitionModel, modelId, manufacturer);
        // Affichage / stockage : privilégier definition.model
        var model = !string.IsNullOrWhiteSpace(definitionModel) ? definitionModel : modelId;

        var parsed = ParseDetailed(device);
        var classification = DeviceClassifier.Classify(parsed.Capabilities, parsed.ExposeTypes, manualRole, identity);
        return new ZigbeeInventoryEntry(
            DeviceInventoryReconciler.NormalizeIeee(ieee!),
            friendly!,
            model,
            parsed.Capabilities,
            parsed.ExposeTypes,
            classification,
            identity);
    }

    private static void Visit(JsonElement item, Dictionary<string, DeviceCapability> found, string? endpoint)
    {
        if (item.ValueKind != JsonValueKind.Object) return;

        var localEndpoint = endpoint;
        if (item.TryGetProperty("endpoint", out var ep) && ep.ValueKind == JsonValueKind.String)
            localEndpoint = ep.GetString();

        if (item.TryGetProperty("features", out var features) && features.ValueKind == JsonValueKind.Array)
            foreach (var child in features.EnumerateArray()) Visit(child, found, localEndpoint);

        if (!item.TryGetProperty("property", out var propertyValue) || propertyValue.ValueKind != JsonValueKind.String) return;
        var property = propertyValue.GetString();
        if (!Validation.ValidProperty(property)) return;

        // access bits Z2M : 1=STATE/published, 2=SET, 4=GET — on n’utilise que read/write déclarés.
        var type = item.TryGetProperty("type", out var kind) ? kind.GetString() ?? "unknown" : "unknown";
        var access = item.TryGetProperty("access", out var accessValue) && accessValue.TryGetInt32(out var bits) ? bits : 0;
        var canRead = (access & 1) != 0 || type is "binary" or "numeric" or "enum" or "text" or "composite";
        // Composites : seuls color / warning sont wrables côté UI (HOM-44) ; list/text exclus.
        var wantsSet = (access & 2) != 0;
        var canWrite = wantsSet && type is not "action";
        if (type == "composite")
            canWrite = wantsSet && DeviceInteractionBuilder.SupportedComposites.Contains(property!);
        if (type is "list" or "text" || property is "pin_code")
            canWrite = false;
        if (property is "action" or "click" or "button")
            canWrite = false;

        var values = item.TryGetProperty("values", out var options) && options.ValueKind == JsonValueKind.Array
            ? options.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray()
            : [];
        if (type == "binary") values = [BinaryValue(item, "value_on", "ON"), BinaryValue(item, "value_off", "OFF")];
        // Sirène : remonter les modes du composite warning si présents dans features.
        if (type == "composite" && property == "warning" && values.Length == 0 &&
            item.TryGetProperty("features", out var warnFeatures) && warnFeatures.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in warnFeatures.EnumerateArray())
            {
                if (f.TryGetProperty("name", out var fn) && fn.GetString() == "mode" &&
                    f.TryGetProperty("values", out var modes) && modes.ValueKind == JsonValueKind.Array)
                {
                    values = modes.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                        .Select(x => x.GetString()!).ToArray();
                    break;
                }
            }
        }

        var capability = new DeviceCapability(
            property!, type, canRead, canWrite,
            Number(item, "value_min"), Number(item, "value_max"), Number(item, "value_step"),
            item.TryGetProperty("unit", out var unit) && unit.ValueKind == JsonValueKind.String ? unit.GetString() : null,
            values,
            localEndpoint);

        // Multicanal : collision property + endpoints distincts → property_l1 / property_l2 (capacités séparées).
        var commandProperty = property!;
        if (localEndpoint is not null &&
            found.TryGetValue(property!, out var existingSame) &&
            !string.Equals(existingSame.Endpoint, localEndpoint, StringComparison.Ordinal))
        {
            commandProperty = property + "_" + localEndpoint;
            if (!Validation.ValidProperty(commandProperty))
                commandProperty = property!;
        }

        if (!found.TryGetValue(commandProperty, out var current) || !current.CanWrite && capability.CanWrite)
            found[commandProperty] = capability with { Property = commandProperty };
    }

    private static double? Number(JsonElement value, string name) =>
        value.TryGetProperty(name, out var child) && child.ValueKind == JsonValueKind.Number && child.TryGetDouble(out var result)
            ? result : null;

    private static string BinaryValue(JsonElement value, string name, string fallback) =>
        value.TryGetProperty(name, out var child) ? child.ValueKind switch
        {
            JsonValueKind.String => child.GetString()!,
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => fallback
        } : fallback;
}

public sealed record ZigbeeExposeParseResult(
    IReadOnlyList<DeviceCapability> Capabilities,
    IReadOnlyList<string> ExposeTypes);
