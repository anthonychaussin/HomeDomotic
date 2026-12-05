using System.Text.Json;

namespace HomeDomotic.Domain;

/// <summary>Option guidée pour l’éditeur de scénarios (trigger / condition / action).</summary>
public sealed record ScenarioSlotOption(
    string Kind,
    string Slot,
    string Property,
    string Label,
    string Ui,
    string? Unit = null,
    double? Minimum = null,
    double? Maximum = null,
    double? Step = null,
    IReadOnlyList<string>? Values = null,
    IReadOnlyList<string>? Operators = null,
    string? DefaultValue = null,
    string Source = "capability");

/// <summary>Propriété connue mais volontairement non contrôlable dans l’UI.</summary>
public sealed record UnsupportedControl(string Property, string Reason);

/// <summary>
/// Construit options de scénario + liste des contrôles exclus, à partir du profil résolu
/// et des capacités (exposes) — sans cas maison codés en dur.
/// </summary>
public static class DeviceInteractionBuilder
{
    public static readonly HashSet<string> ExcludedWriteTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "list", "text"
    };

    public static readonly HashSet<string> SupportedComposites = new(StringComparer.OrdinalIgnoreCase)
    {
        "color", "warning"
    };

    private static readonly string[] CompareOps = ["eq", "neq", "lt", "lte", "gt", "gte"];
    private static readonly string[] EqOps = ["eq", "neq"];

    public static (IReadOnlyList<ScenarioSlotOption> Options, IReadOnlyList<UnsupportedControl> Unsupported)
        Build(ResolvedDeviceProfile profile, IReadOnlyList<DeviceCapability>? capabilities)
    {
        var caps = capabilities ?? [];
        var unsupported = new List<UnsupportedControl>();
        var seenUn = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cap in caps)
        {
            if (!seenUn.Add(cap.Property)) continue;
            if (ExcludedWriteTypes.Contains(cap.Type) || cap.Property is "pin_code")
            {
                unsupported.Add(new(cap.Property,
                    cap.Type == "list" ? "Liste Z2M non éditée dans l’UI (volontaire)."
                    : "Texte libre / PIN exclus volontairement de l’UI."));
                continue;
            }
            if (cap.Type == "composite" && !SupportedComposites.Contains(cap.Property))
            {
                unsupported.Add(new(cap.Property,
                    $"Composite « {cap.Property} » non rendu (ex. level_config) — masqué."));
            }
        }

        var byProp = caps.GroupBy(c => c.Property, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var options = new List<ScenarioSlotOption>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // 1) Slots catalogue Domain (libellés FR) si la propriété existe réellement.
        var def = DeviceTypeCatalog.Get(profile.TypeId);
        foreach (var slot in def.Scenario)
        {
            if (slot.Property is null)
            {
                // Trigger générique sans propriété : proposer la première mesure / state lisible
                continue;
            }
            if (!PropertyAvailable(slot.Property, profile, byProp)) continue;
            var key = slot.Slot + "|" + slot.Kind + "|" + slot.Property;
            if (!seen.Add(key)) continue;
            var meta = MetaFor(slot.Property, profile, byProp);
            var kind = slot.Kind;
            var ui = meta.Ui;
            options.Add(new ScenarioSlotOption(
                kind, slot.Slot, slot.Property, slot.Label, ui,
                meta.Unit, meta.Minimum, meta.Maximum, meta.Step, meta.Values,
                slot.Slot == "condition" ? OperatorsFor(ui, meta.Values) : null,
                slot.DefaultValue, "catalog"));
        }

        // 2) Toutes les propriétés lisibles → trigger + condition
        foreach (var prop in ReadableProperties(profile, byProp))
        {
            var meta = MetaFor(prop, profile, byProp);
            var label = DeviceTypeCatalog.LabelForProperty(prop);
            if (seen.Add("trigger|device.changed|" + prop))
            {
                options.Add(new ScenarioSlotOption(
                    "device.changed", "trigger", prop, label + " change", meta.Ui,
                    meta.Unit, meta.Minimum, meta.Maximum, meta.Step, meta.Values,
                    null, DefaultFor(meta), "capability"));
            }
            if (seen.Add("condition|device.value|" + prop))
            {
                options.Add(new ScenarioSlotOption(
                    "device.value", "condition", prop, label, meta.Ui,
                    meta.Unit, meta.Minimum, meta.Maximum, meta.Step, meta.Values,
                    OperatorsFor(meta.Ui, meta.Values), DefaultFor(meta), "capability"));
            }
        }

        // 3) Propriétés wrables → actions (hors exclus)
        foreach (var control in profile.Controls.Where(c => c.Write))
        {
            if (control.Property == "power_schedule") continue;
            if (ExcludedWriteTypes.Contains(byProp.GetValueOrDefault(control.Property)?.Type ?? "")) continue;
            if (control.Property == "pin_code") continue;
            if (!seen.Add("action|device.set|" + control.Property)) continue;
            options.Add(new ScenarioSlotOption(
                "device.set", "action", control.Property, control.Label, control.Ui,
                control.Unit, control.Minimum, control.Maximum, control.Step, control.Values,
                null, DefaultFor(new FacetMeta(control.Ui, control.Unit, control.Minimum, control.Maximum, control.Step, control.Values)),
                "capability"));
        }
        foreach (var setting in profile.Settings.Where(c => c.Write && c.Ui != "schedule"))
        {
            if (ExcludedWriteTypes.Contains(byProp.GetValueOrDefault(setting.Property)?.Type ?? "")) continue;
            if (!seen.Add("action|device.set|" + setting.Property)) continue;
            options.Add(new ScenarioSlotOption(
                "device.set", "action", setting.Property, setting.Label, setting.Ui,
                setting.Unit, setting.Minimum, setting.Maximum, setting.Step, setting.Values,
                null, DefaultFor(new FacetMeta(setting.Ui, setting.Unit, setting.Minimum, setting.Maximum, setting.Step, setting.Values)),
                "capability"));
        }

        return (options, unsupported);
    }

    private static bool PropertyAvailable(string property, ResolvedDeviceProfile profile,
        IReadOnlyDictionary<string, DeviceCapability> byProp) =>
        byProp.ContainsKey(property) ||
        profile.Controls.Any(c => c.Property == property) ||
        profile.Measures.Any(m => m.Property == property) ||
        profile.Settings.Any(s => s.Property == property) ||
        (profile.State.ValueKind == JsonValueKind.Object && profile.State.TryGetProperty(property, out _));

    private static IEnumerable<string> ReadableProperties(
        ResolvedDeviceProfile profile, IReadOnlyDictionary<string, DeviceCapability> byProp)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in profile.Measures) set.Add(m.Property);
        foreach (var c in profile.Controls) set.Add(c.Property);
        foreach (var (prop, cap) in byProp)
        {
            if (cap.CanRead || !cap.CanWrite) set.Add(prop);
            if (prop is "action" or "click" or "button") set.Add(prop);
        }
        if (profile.State.ValueKind == JsonValueKind.Object)
            foreach (var p in profile.State.EnumerateObject())
                if (!IsNoise(p.Name)) set.Add(p.Name);
        set.Remove("power_schedule");
        foreach (var n in set.Where(IsNoise).ToList()) set.Remove(n);
        return set.OrderBy(p => p, StringComparer.Ordinal);
    }

    private static bool IsNoise(string property) =>
        property is "linkquality" or "update" or "update_available" or "update_state"
            or "last_seen" or "elapsed";

    private readonly record struct FacetMeta(
        string Ui, string? Unit, double? Minimum, double? Maximum, double? Step, IReadOnlyList<string>? Values);

    private static FacetMeta MetaFor(string property, ResolvedDeviceProfile profile,
        IReadOnlyDictionary<string, DeviceCapability> byProp)
    {
        var facet = profile.Controls.FirstOrDefault(c => c.Property == property)
                    ?? profile.Measures.FirstOrDefault(m => m.Property == property)
                    ?? profile.Settings.FirstOrDefault(s => s.Property == property);
        if (facet is not null)
            return new(facet.Ui, facet.Unit, facet.Minimum, facet.Maximum, facet.Step, facet.Values);
        if (byProp.TryGetValue(property, out var cap))
        {
            var ui = cap.Type switch
            {
                "binary" => "toggle",
                "enum" => "enum",
                "numeric" => "range",
                "composite" when property == "color" => "color",
                "composite" when property == "warning" => "enum",
                _ => cap.Values is { Count: > 0 } ? "enum" : "readonly"
            };
            return new(ui, cap.Unit, cap.Minimum, cap.Maximum, cap.Step, cap.Values);
        }
        return new("readonly", null, null, null, null, null);
    }

    private static IReadOnlyList<string> OperatorsFor(string ui, IReadOnlyList<string>? values) =>
        ui is "range" or "readonly" && values is null or { Count: 0 } ? CompareOps : EqOps;

    private static string? DefaultFor(FacetMeta meta)
    {
        if (meta.Values is { Count: > 0 }) return JsonSerializer.Serialize(meta.Values[0]);
        if (meta.Ui == "toggle") return "true";
        if (meta.Minimum is not null) return meta.Minimum.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return null;
    }
}
