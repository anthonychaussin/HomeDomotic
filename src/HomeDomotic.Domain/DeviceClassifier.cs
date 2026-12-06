namespace HomeDomotic.Domain;

/// <summary>
/// Résultat de classification (séparé du calcul des commandes).
/// <see cref="NeedsReview"/> : type ambigu → « À vérifier », correction manuelle prioritaire.
/// </summary>
public sealed record ClassificationResult(
    string TypeId,
    bool NeedsReview,
    string Reason,
    string? MatchedModelKey = null);

/// <summary>
/// Classifie un appareil Zigbee de façon générique (exposes / capacités),
/// sans dépendre des appareils d’une maison particulière.
/// Priorité : 1) correction manuelle, 2) catalogue de modèles, 3) type d’expose,
/// 4) règles par capacités, 5) « À vérifier ».
/// Le modèle / type donne le rôle, jamais des droits de commande.
/// </summary>
public static class DeviceClassifier
{
    /// <summary>Types d’expose Z2M de premier niveau utiles pour la classification.</summary>
    public static readonly HashSet<string> ExplicitExposeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "light", "switch", "cover", "climate", "lock", "fan"
    };

    public static ClassificationResult Classify(
        IReadOnlyList<DeviceCapability> capabilities,
        IReadOnlyList<string> exposeTypes,
        string? manualRole = null,
        ZigbeeModelIdentity? model = null)
    {
        // 1) Correction manuelle (assignment.role) toujours prioritaire.
        if (!string.IsNullOrWhiteSpace(manualRole))
        {
            var fromRole = FromManualRole(manualRole);
            if (fromRole is not null)
                return new ClassificationResult(fromRole, NeedsReview: false, "Rôle manuel : " + manualRole);
        }

        // 2) Catalogue de modèles connus
        if (model is not null)
        {
            var entry = DeviceModelCatalog.Find(model);
            if (entry is not null)
            {
                if (!DeviceModelCatalog.CompatibleWithCapabilities(entry.TypeId, capabilities))
                {
                    return new(
                        DeviceTypeCatalog.Unverified,
                        NeedsReview: true,
                        $"Conflit modèle « {entry.ModelKey} » ({entry.TypeId}) vs exposes wrables",
                        entry.ModelKey);
                }

                return new(
                    entry.TypeId,
                    NeedsReview: false,
                    "Catalogue modèles : " + entry.Label,
                    entry.ModelKey);
            }
        }

        var types = exposeTypes
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // 3) Type explicite déclaré dans exposes (générique Z2M)
        if (types.Contains("light"))
            return new(DeviceTypeCatalog.Light, false, "Expose Z2M de type light");
        if (types.Contains("cover"))
            return new(DeviceTypeCatalog.Cover, false, "Expose Z2M de type cover");
        if (types.Contains("lock"))
            return new(DeviceTypeCatalog.Lock, false, "Expose Z2M de type lock");
        if (types.Contains("fan"))
            return new(DeviceTypeCatalog.Fan, false, "Expose Z2M de type fan");
        if (types.Contains("climate"))
        {
            if (HasThermostatControls(capabilities))
                return new(DeviceTypeCatalog.Thermostat, false, "Expose climate avec consignes");
            return new(DeviceTypeCatalog.Thermostat, false, "Expose Z2M de type climate");
        }
        if (types.Contains("switch") && HasLightingWrites(capabilities))
            return new(DeviceTypeCatalog.Light, false, "Expose switch avec luminosité/couleur");
        if (types.Contains("switch") && HasPowerMeter(capabilities))
            return new(DeviceTypeCatalog.Switch, false, "Expose switch avec mesure de puissance");
        if (types.Contains("switch") && OnlyOnOffActuator(capabilities))
            return new(DeviceTypeCatalog.Unverified, true, "Expose switch ON/OFF ambigu (prise ou interrupteur)");

        // 4) Règles par capacités (universelles)
        if (HasActionOnly(capabilities))
            return new(DeviceTypeCatalog.Remote, false, "Événements action / boutons, pas d’actionneur");
        if (HasLightingWrites(capabilities))
            return new(DeviceTypeCatalog.Light, false, "Capacités luminosité / couleur");
        if (HasCoverWrites(capabilities))
            return new(DeviceTypeCatalog.Cover, false, "Capacités volet (state OPEN/CLOSE et/ou position)");
        if (HasLockWrites(capabilities))
            return new(DeviceTypeCatalog.Lock, false, "Capacités serrure");
        if (HasFanWrites(capabilities))
            return new(DeviceTypeCatalog.Fan, false, "Capacités ventilateur");
        if (HasThermostatControls(capabilities))
            return new(DeviceTypeCatalog.Thermostat, false, "Consignes / mode thermostat");
        // Capteurs de sécurité avant sirène : beaucoup de détecteurs fumée/fuite exposent aussi warning/alarm.
        if (HasSmoke(capabilities))
            return new(DeviceTypeCatalog.Smoke, false, "Détection fumée / gaz / CO");
        if (HasWaterLeak(capabilities))
            return new(DeviceTypeCatalog.WaterLeak, false, "Détection de fuite d’eau");
        if (HasContact(capabilities) && !HasOnOffWrite(capabilities))
            return new(DeviceTypeCatalog.Contact, false, "Contact porte / fenêtre");
        if (HasAirQuality(capabilities))
            return new(DeviceTypeCatalog.AirQuality, false, "Qualité de l’air");
        if (HasSiren(capabilities))
            return new(DeviceTypeCatalog.Siren, false, "Alarme / sirène");
        if (HasPresence(capabilities) && !HasClimateReads(capabilities))
            return new(DeviceTypeCatalog.Presence, false, "Présence / occupancy");
        if (HasPresence(capabilities) && HasWritablePresenceSettings(capabilities))
            return new(DeviceTypeCatalog.Presence, false, "Radar de présence");
        if (HasMeter(capabilities))
            return new(DeviceTypeCatalog.Meter, false, "Index / compteur d’énergie");
        if (HasClimateReads(capabilities) && !HasOnOffWrite(capabilities) && !HasThermostatControls(capabilities))
            return new(DeviceTypeCatalog.ClimateSensor, false, "Mesures climat");
        if (HasPowerMeter(capabilities) && HasOnOffWrite(capabilities))
            return new(DeviceTypeCatalog.Switch, false, "ON/OFF + puissance/énergie");
        if (OnlyOnOffActuator(capabilities))
            return new(DeviceTypeCatalog.Unverified, true, "ON/OFF seul : type à vérifier manuellement");
        if (capabilities.Count == 0)
            return new(DeviceTypeCatalog.Unverified, true, "Aucune capacité déclarée");

        if (capabilities.All(c => !c.CanWrite))
        {
            if (HasClimateReads(capabilities))
                return new(DeviceTypeCatalog.ClimateSensor, false, "Mesures en lecture seule");
            return new(DeviceTypeCatalog.Generic, false, "Infos en lecture seule, aucune commande");
        }

        // 5) À vérifier
        return new(DeviceTypeCatalog.Unverified, true, "Profil de capacités non tranché");
    }

    public static string? FromManualRole(string role) => role switch
    {
        "light" => DeviceTypeCatalog.Light,
        "plug" => DeviceTypeCatalog.Switch,
        "shutter" => DeviceTypeCatalog.Cover,
        "sensor" => DeviceTypeCatalog.ClimateSensor,
        "presence" => DeviceTypeCatalog.Presence,
        "remote" => DeviceTypeCatalog.Remote,
        "thermostat" or "heater" => DeviceTypeCatalog.Thermostat,
        "lock" => DeviceTypeCatalog.Lock,
        "fan" => DeviceTypeCatalog.Fan,
        "siren" => DeviceTypeCatalog.Siren,
        "contact" => DeviceTypeCatalog.Contact,
        "water_leak" => DeviceTypeCatalog.WaterLeak,
        "smoke" => DeviceTypeCatalog.Smoke,
        "air_quality" => DeviceTypeCatalog.AirQuality,
        "other" => DeviceTypeCatalog.Generic,
        _ => null
    };

    public static string? SuggestedRole(string typeId) => typeId switch
    {
        DeviceTypeCatalog.Light => "light",
        DeviceTypeCatalog.Switch => "plug",
        DeviceTypeCatalog.Cover => "shutter",
        DeviceTypeCatalog.ClimateSensor or DeviceTypeCatalog.Presence
            or DeviceTypeCatalog.Contact or DeviceTypeCatalog.WaterLeak
            or DeviceTypeCatalog.Smoke or DeviceTypeCatalog.AirQuality => "sensor",
        DeviceTypeCatalog.Thermostat => "thermostat",
        DeviceTypeCatalog.Remote => "remote",
        DeviceTypeCatalog.Lock => "lock",
        DeviceTypeCatalog.Fan => "fan",
        DeviceTypeCatalog.Siren => "siren",
        DeviceTypeCatalog.Unverified => null,
        _ => "other"
    };

    private static bool HasLightingWrites(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.CanWrite && c.Property is "brightness" or "color_temp" or "color" or "color_hs" or "color_xy");

    private static bool HasCoverWrites(IReadOnlyList<DeviceCapability> caps)
    {
        var state = caps.FirstOrDefault(c => c.Property == "state" && c.CanWrite);
        var openClose = state?.Values?.Any(v => v is "OPEN" or "CLOSE") == true;
        var position = caps.Any(c => c.CanWrite && c.Property is "position" or "tilt");
        return openClose || position;
    }

    private static bool HasLockWrites(IReadOnlyList<DeviceCapability> caps)
    {
        if (caps.Any(c => c.CanWrite && c.Property is "lock_state")) return true;
        var state = caps.FirstOrDefault(c => c.Property == "state" && c.CanWrite);
        return state?.Values?.Any(v => v is "LOCK" or "UNLOCK") == true;
    }

    private static bool HasFanWrites(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.CanWrite && c.Property is "fan_mode" or "percentage")
        || (caps.Any(c => c.Property == "fan_mode") && HasOnOffWrite(caps));

    private static bool HasThermostatControls(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.Property is "occupied_heating_setpoint" or "current_heating_setpoint"
            or "occupied_cooling_setpoint" or "system_mode" or "pi_heating_demand")
        || (caps.Any(c => c.Property == "local_temperature") &&
            caps.Any(x => x.CanWrite && x.Property is "occupied_heating_setpoint" or "current_heating_setpoint" or "system_mode"));

    private static bool HasSiren(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.Property is "warning" or "siren_state" ||
                      (c.Property == "alarm" && c.CanWrite));

    private static bool HasSmoke(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.Property is "smoke" or "gas" or "carbon_monoxide");

    private static bool HasWaterLeak(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.Property == "water_leak");

    private static bool HasContact(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.Property == "contact");

    private static bool HasAirQuality(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.Property is "co2" or "voc" or "pm25" or "pm10" or "formaldehyde");

    private static bool HasOnOffWrite(IReadOnlyList<DeviceCapability> caps)
    {
        var state = caps.FirstOrDefault(c => c.Property == "state" && c.CanWrite);
        return state?.Values?.Any(v => v is "ON" or "OFF") == true
               || (state is not null && state.Type == "binary");
    }

    private static bool OnlyOnOffActuator(IReadOnlyList<DeviceCapability> caps)
    {
        if (!HasOnOffWrite(caps)) return false;
        if (HasLightingWrites(caps) || HasCoverWrites(caps) || HasPowerMeter(caps) || HasFanWrites(caps) || HasLockWrites(caps))
            return false;
        var writes = caps.Where(c => c.CanWrite).Select(c => c.Property).ToHashSet(StringComparer.Ordinal);
        // power_on_behavior / identify seuls à côté de state restent ambigus
        writes.Remove("power_on_behavior");
        writes.Remove("identify");
        return writes.SetEquals(new[] { "state" }) || writes.Count == 0;
    }

    private static bool HasPowerMeter(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.Property is "power" or "energy" or "current" or "voltage" or "power_factor");

    private static bool HasClimateReads(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.Property is "temperature" or "humidity" or "pressure" or "local_temperature");

    private static bool HasPresence(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.Property is "occupancy" or "presence");

    private static bool HasWritablePresenceSettings(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.CanWrite && c.Property is "fading_time" or "detection_distance" or "detection_range"
            or "motion_detection_sensitivity" or "static_detection_sensitivity");

    private static bool HasMeter(IReadOnlyList<DeviceCapability> caps) =>
        caps.Any(c => c.Property is "active_register_tier_delivered" or "current_summ_delivered"
            || (c.Property.StartsWith("current_tier", StringComparison.Ordinal) && c.Property.EndsWith("_summ_delivered", StringComparison.Ordinal)));

    private static bool HasActionOnly(IReadOnlyList<DeviceCapability> caps)
    {
        if (!caps.Any(c => c.Property is "action" or "click" or "button")) return false;
        return !caps.Any(c => c.CanWrite && c.Property is not ("action" or "click" or "button" or "identify"));
    }
}
