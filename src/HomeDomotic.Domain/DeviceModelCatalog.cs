namespace HomeDomotic.Domain;

/// <summary>
/// Entrée du catalogue de modèles Zigbee connus (une ligne = un modèle).
/// Donne le type / rôle / particularités — jamais des droits de commande
/// (les contrôles restent limités aux exposes wrables).
/// </summary>
public sealed record DeviceModelEntry(
    string ModelKey,
    string TypeId,
    string Label,
    string? SuggestedRole = null,
    string? Manufacturer = null,
    IReadOnlyList<string>? AlternateKeys = null,
    IReadOnlyList<string>? Channels = null,
    string? Notes = null,
    bool CoverUsesClosureScale = false);

/// <summary>Identité modèle extraite de l’inventaire Z2M.</summary>
public sealed record ZigbeeModelIdentity(
    string? DefinitionModel,
    string? ModelId,
    string? Manufacturer);

/// <summary>
/// Table de données simple et extensible : modèles de la maison déjà connus.
/// Clé principale = <c>definition.model</c> Z2M ; repli = <c>model_id</c>/<c>modelID</c>
/// puis <c>manufacturer</c> + model_id.
/// </summary>
public static class DeviceModelCatalog
{
    public static IReadOnlyList<DeviceModelEntry> All { get; } =
    [
        // Volets Profalux
        new("MOT-C1ZxxC/F", DeviceTypeCatalog.Cover, "Profalux MOT-C1ZxxC/F",
            SuggestedRole: "shutter", Manufacturer: "Profalux",
            AlternateKeys: ["MOT-C1ZxxC_F", "MOT-C1ZxxC"],
            Notes: "invert_cover Z2M : position = % fermeture (rouleau).",
            CoverUsesClosureScale: true),

        // Télécommandes Profalux
        new("MAI-ZTM20C", DeviceTypeCatalog.Remote, "Profalux MAI-ZTM20C (individuelle)",
            SuggestedRole: "remote", Manufacturer: "Profalux",
            Notes: "Télécommande individuelle ; pas d’actionneur."),
        new("MAI-ZTP20F", DeviceTypeCatalog.Remote, "Profalux MAI-ZTP20F (générale)",
            SuggestedRole: "remote", Manufacturer: "Profalux",
            Notes: "Télécommande générale de groupe."),

        // Prise NOUS (Aquarium)
        new("A7Z", DeviceTypeCatalog.Switch, "NOUS A7Z",
            SuggestedRole: "plug", Manufacturer: "NOUS",
            AlternateKeys: ["Nous A7Z", "NOUS A7Z"]),

        // Autres familles de prises (voyant LED) — fixtures / compatibilité
        new("WNP10", DeviceTypeCatalog.Switch, "Legrand WNP10",
            SuggestedRole: "plug", Manufacturer: "Legrand",
            AlternateKeys: ["WNRR15", "WNRR20", "067775", "741811"]),
        new("ZOT60", DeviceTypeCatalog.Switch, "AVATTO ZOT60",
            SuggestedRole: "plug", Manufacturer: "AVATTO"),
        new("E22xx", DeviceTypeCatalog.Switch, "IKEA TRADFRI outlet",
            SuggestedRole: "plug", Manufacturer: "IKEA",
            AlternateKeys: ["E22x4", "E2204", "E2213"]),

        // Capteur climat SONOFF
        new("SNZB-02P", DeviceTypeCatalog.ClimateSensor, "SONOFF SNZB-02P",
            SuggestedRole: "sensor", Manufacturer: "SONOFF",
            AlternateKeys: ["SNZB-02", "SONOFF SNZB-02P"]),

        // Radar présence HOBEIAN
        new("ZG-204ZK", DeviceTypeCatalog.Presence, "HOBEIAN ZG-204ZK",
            SuggestedRole: "sensor", Manufacturer: "HOBEIAN",
            AlternateKeys: ["ZG-204ZL", "HOBEIAN ZG-204ZK"],
            Notes: "Radar mmWave ; réglages fading_time / distance."),

        // Linky
        new("ZLinky_TIC", DeviceTypeCatalog.Meter, "LiXee ZLinky_TIC",
            SuggestedRole: "other", Manufacturer: "LiXee",
            AlternateKeys: ["ZLinky", "LiXee ZLinky_TIC"],
            Notes: "Compteur Linky / index Tempo."),

        // Lexman / ADEO (maison)
        new("83633205", DeviceTypeCatalog.ClimateSensor, "Lexman / ADEO 83633205 (4-en-1)",
            SuggestedRole: "sensor", Manufacturer: "ADEO",
            AlternateKeys: ["ADEO_83633205", "Lexman 83633205"],
            Notes: "Température, humidité, lux, occupancy."),
        new("Gdansk", DeviceTypeCatalog.Light, "Lexman / ADEO Gdansk",
            SuggestedRole: "light", Manufacturer: "ADEO",
            AlternateKeys: ["LEXMAN Gdansk", "ENKI Gdansk", "9C.A8.D5"],
            Notes: "Ampoule RGB / blanc variable."),
    ];

    public static DeviceModelEntry? Find(ZigbeeModelIdentity identity)
    {
        var def = Norm(identity.DefinitionModel);
        var mid = Norm(identity.ModelId);
        var mfr = Norm(identity.Manufacturer);

        foreach (var entry in All)
        {
            if (KeyEquals(entry.ModelKey, def) || KeyEquals(entry.ModelKey, mid))
                return entry;
            if (entry.AlternateKeys is not null)
                foreach (var alt in entry.AlternateKeys)
                    if (KeyEquals(alt, def) || KeyEquals(alt, mid))
                        return entry;
        }

        // Repli manufacturer + model_id
        if (!string.IsNullOrEmpty(mfr) && !string.IsNullOrEmpty(mid))
        {
            var composite = mfr + " " + mid;
            foreach (var entry in All)
            {
                if (KeyEquals(entry.ModelKey, composite)) return entry;
                if (!string.IsNullOrEmpty(entry.Manufacturer) &&
                    KeyEquals(entry.Manufacturer, mfr) &&
                    (KeyEquals(entry.ModelKey, mid) ||
                     entry.AlternateKeys?.Any(a => KeyEquals(a, mid)) == true))
                    return entry;
            }
        }

        return null;
    }

    /// <summary>
    /// Le modèle donne le type attendu ; les exposes doivent encore le supporter
    /// (sinon conflit → À vérifier). N’accorde aucun droit de commande.
    /// </summary>
    public static bool CompatibleWithCapabilities(string typeId, IReadOnlyList<DeviceCapability> caps)
    {
        return typeId switch
        {
            DeviceTypeCatalog.Cover =>
                HasWritable(caps, "position") || HasWritable(caps, "tilt") ||
                HasStateValues(caps, "OPEN", "CLOSE"),
            DeviceTypeCatalog.Light =>
                HasWritable(caps, "brightness") || HasWritable(caps, "color_temp") ||
                HasWritable(caps, "color") || HasOnOff(caps),
            DeviceTypeCatalog.Switch => HasOnOff(caps),
            DeviceTypeCatalog.Remote =>
                caps.Any(c => c.Property is "action" or "click" or "button") || caps.Count == 0,
            DeviceTypeCatalog.ClimateSensor =>
                caps.Any(c => c.Property is "temperature" or "humidity" or "pressure" or "illuminance" or "local_temperature"),
            DeviceTypeCatalog.Thermostat =>
                caps.Any(c => c.Property is "occupied_heating_setpoint" or "current_heating_setpoint"
                    or "system_mode" or "local_temperature" or "occupied_cooling_setpoint"),
            DeviceTypeCatalog.Presence =>
                caps.Any(c => c.Property is "occupancy" or "presence"),
            DeviceTypeCatalog.Meter =>
                caps.Any(c => c.Property is "active_register_tier_delivered" or "current_summ_delivered" or "energy" or "power"
                    || (c.Property.StartsWith("current_tier", StringComparison.Ordinal) &&
                        c.Property.EndsWith("_summ_delivered", StringComparison.Ordinal))),
            DeviceTypeCatalog.Lock =>
                HasStateValues(caps, "LOCK", "UNLOCK") || caps.Any(c => c.Property is "lock_state"),
            DeviceTypeCatalog.Fan =>
                caps.Any(c => c.Property is "fan_mode" or "percentage") || HasOnOff(caps),
            DeviceTypeCatalog.Siren =>
                caps.Any(c => c.Property is "warning" or "alarm" or "siren_state"),
            DeviceTypeCatalog.Contact =>
                caps.Any(c => c.Property == "contact"),
            DeviceTypeCatalog.WaterLeak =>
                caps.Any(c => c.Property == "water_leak"),
            DeviceTypeCatalog.Smoke =>
                caps.Any(c => c.Property is "smoke" or "gas" or "carbon_monoxide"),
            DeviceTypeCatalog.AirQuality =>
                caps.Any(c => c.Property is "co2" or "voc" or "pm25" or "pm10" or "formaldehyde"),
            DeviceTypeCatalog.Generic or DeviceTypeCatalog.Unverified => true,
            _ => true
        };
    }

    private static bool HasWritable(IReadOnlyList<DeviceCapability> caps, string property) =>
        caps.Any(c => c.CanWrite && c.Property == property);

    private static bool HasOnOff(IReadOnlyList<DeviceCapability> caps)
    {
        var state = caps.FirstOrDefault(c => c.Property == "state" && c.CanWrite);
        return state is not null && (
            state.Type == "binary" ||
            state.Values?.Any(v => v is "ON" or "OFF") == true);
    }

    private static bool HasStateValues(IReadOnlyList<DeviceCapability> caps, params string[] values)
    {
        var state = caps.FirstOrDefault(c => c.Property == "state" && c.CanWrite);
        return state?.Values is not null && values.Any(v => state.Values.Contains(v));
    }

    private static string? Norm(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool KeyEquals(string a, string? b) =>
        !string.IsNullOrEmpty(b) &&
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
