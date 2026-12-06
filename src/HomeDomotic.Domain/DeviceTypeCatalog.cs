using System.Text.Json;

namespace HomeDomotic.Domain;

/// <summary>Facet UI/API : contrôle, mesure ou réglage d’un type d’appareil.</summary>
public sealed record DeviceFacet(
    string Property,
    string Label,
    string Ui,
    string? Unit = null,
    double? Minimum = null,
    double? Maximum = null,
    double? Step = null,
    IReadOnlyList<string>? Values = null,
    bool Write = false,
    bool Read = true);

public sealed record ScenarioCapability(
    string Kind,
    string Label,
    string Slot,
    string? Property = null,
    string? DefaultValue = null);

public sealed record DeviceTypeDefinition(
    string Id,
    string Label,
    string Accent,
    string Icon,
    IReadOnlyList<DeviceFacet> Controls,
    IReadOnlyList<DeviceFacet> Measures,
    IReadOnlyList<DeviceFacet> Settings,
    IReadOnlyList<string> Stats,
    IReadOnlyList<string> Events,
    IReadOnlyList<ScenarioCapability> Scenario);

/// <summary>Catalogue central des types d’appareils (vérité partagée web / Android / scénarios).</summary>
public static class DeviceTypeCatalog
{
    public const string Light = "light";
    public const string Switch = "switch";
    public const string Cover = "cover";
    public const string ClimateSensor = "climate_sensor";
    /// <summary>Thermostat / vanne (expose climate avec consignes).</summary>
    public const string Thermostat = "thermostat";
    public const string Presence = "presence";
    public const string Meter = "meter";
    public const string Remote = "remote";
    public const string Lock = "lock";
    public const string Fan = "fan";
    public const string Siren = "siren";
    public const string Contact = "contact";
    public const string WaterLeak = "water_leak";
    public const string Smoke = "smoke";
    public const string AirQuality = "air_quality";
    public const string Generic = "generic";
    /// <summary>Type ambigu après découverte Z2M — correction manuelle attendue.</summary>
    public const string Unverified = "unverified";

    public static IReadOnlyList<DeviceTypeDefinition> All { get; } =
    [
        new(Light, "Ampoule", "#F2C27A", "light",
            Controls: [
                Facet("state", "Allumer / éteindre", "toggle", Write: true, Values: ["ON", "OFF"]),
                Facet("brightness", "Luminosité", "range", Unit: "%", Minimum: 0, Maximum: 100, Step: 1, Write: true),
                Facet("color_temp", "Chaleur de blanc", "range", Minimum: 153, Maximum: 370, Step: 1, Write: true),
                Facet("color", "Couleur", "color", Write: true)
            ],
            Measures: [],
            Settings: [
                Facet("power_schedule", "Période d’allumage", "schedule", Write: true)
            ],
            Stats: ["on_time_today", "on_time_week", "energy_estimate"],
            Events: ["state_changed"],
            Scenario: [
                Slot("device.changed", "L’ampoule change d’état", "trigger", "state"),
                Slot("device.value", "État de l’ampoule", "condition", "state", "\"ON\""),
                Slot("device.set", "Commander l’ampoule", "action", "state", "\"ON\"")
            ]),
        new(Switch, "Prise connectée", "#E8A838", "switch",
            Controls: [
                Facet("state", "Allumer / éteindre", "toggle", Write: true, Values: ["ON", "OFF"])
            ],
            Measures: [
                Facet("power", "Puissance", "readonly", Unit: "W"),
                Facet("energy", "Énergie", "readonly", Unit: "kWh")
            ],
            Settings: LedIndicatorCatalog.SwitchSettingsFacets(),
            Stats: ["on_time_today", "energy_estimate"],
            Events: ["state_changed"],
            Scenario: [
                Slot("device.changed", "La prise change d’état", "trigger", "state"),
                Slot("device.value", "État de la prise", "condition", "state", "\"ON\""),
                Slot("device.set", "Commander la prise", "action", "state", "\"ON\"")
            ]),
        new(Cover, "Volet", "#6B8CAE", "cover",
            Controls: [
                Facet("state", "Mouvement", "enum", Write: true, Values: ["OPEN", "CLOSE", "STOP"]),
                // % d’ouverture humain (100 = ouvert) — le fil Z2M reste en déploiement de rouleau
                Facet("position", "Ouverture", "range", Unit: "%", Minimum: 0, Maximum: 100, Step: 1, Write: true),
                Facet("tilt", "Lames", "range", Unit: "%", Minimum: 0, Maximum: 100, Step: 1, Write: true)
            ],
            Measures: [],
            Settings: [],
            Stats: [],
            Events: ["state_changed", "position_changed"],
            Scenario: [
                Slot("device.changed", "Le volet change", "trigger", "state"),
                Slot("device.value", "Ouverture du volet", "condition", "position", "10"),
                Slot("device.set", "Commander le volet", "action", "state", "\"OPEN\"")
            ]),
        new(ClimateSensor, "Capteur climat", "#3DB8A8", "sensor",
            Controls: [],
            Measures: [
                Facet("temperature", "Température", "readonly", Unit: "°C"),
                Facet("humidity", "Humidité", "readonly", Unit: "%"),
                Facet("pressure", "Pression", "readonly", Unit: "hPa"),
                Facet("illuminance", "Luminosité", "readonly", Unit: "lx"),
                Facet("battery", "Batterie", "readonly", Unit: "%")
            ],
            Settings: [],
            Stats: [],
            Events: ["measure_changed"],
            Scenario: [
                Slot("device.changed", "Une mesure change", "trigger", "temperature"),
                Slot("device.value", "Comparer une mesure", "condition", "temperature", "20")
            ]),
        new(Thermostat, "Thermostat", "#D4784A", "thermostat",
            Controls: [
                Facet("system_mode", "Mode", "enum", Write: true),
                Facet("occupied_heating_setpoint", "Consigne chauffage", "range", Unit: "°C", Write: true),
                Facet("current_heating_setpoint", "Consigne", "range", Unit: "°C", Write: true),
                Facet("occupied_cooling_setpoint", "Consigne froid", "range", Unit: "°C", Write: true),
                Facet("local_temperature_calibration", "Calibration", "range", Unit: "°C", Write: true),
                Facet("preset", "Préréglage", "enum", Write: true)
            ],
            Measures: [
                Facet("local_temperature", "Température", "readonly", Unit: "°C"),
                Facet("running_state", "État", "readonly"),
                Facet("pi_heating_demand", "Demande chaleur", "readonly", Unit: "%"),
                Facet("battery", "Batterie", "readonly", Unit: "%")
            ],
            Settings: [
                Facet("child_lock", "Sécurité enfant", "toggle", Write: true)
            ],
            Stats: [],
            Events: ["setpoint_changed", "mode_changed"],
            Scenario: [
                Slot("device.changed", "Le thermostat change", "trigger", "local_temperature"),
                Slot("device.value", "Température locale", "condition", "local_temperature", "20"),
                Slot("device.set", "Changer la consigne", "action", "occupied_heating_setpoint", "20")
            ]),
        new(Presence, "Radar de présence", "#3DB8A8", "sensor",
            Controls: [],
            Measures: [
                Facet("occupancy", "Présence", "presence"),
                Facet("presence", "Présence", "presence"),
                Facet("illuminance", "Luminosité", "readonly", Unit: "lx")
            ],
            Settings: [
                Facet("fading_time", "Délai d’absence", "range", Unit: "s", Minimum: 0, Maximum: 600, Step: 1, Write: true),
                Facet("detection_distance", "Distance", "range", Unit: "m", Minimum: 0, Maximum: 10, Step: 0.1, Write: true),
                Facet("detection_range", "Distance", "range", Unit: "m", Minimum: 0, Maximum: 10, Step: 0.1, Write: true),
                Facet("motion_detection_sensitivity", "Sensibilité mouvement", "range", Minimum: 0, Maximum: 10, Step: 1, Write: true),
                Facet("static_detection_sensitivity", "Sensibilité présence", "range", Minimum: 0, Maximum: 10, Step: 1, Write: true),
                Facet("indicator", LedIndicatorCatalog.Label("indicator"), "toggle", Write: true),
                Facet("anti_interference", "Anti-interférences", "toggle", Write: true)
            ],
            Stats: [],
            Events: ["occupancy_changed"],
            Scenario: [
                Slot("device.changed", "Présence détectée ou libérée", "trigger", "occupancy", "true"),
                Slot("device.value", "Pièce occupée / libre", "condition", "occupancy", "true")
            ]),
        new(Meter, "Compteur Linky", "#9A7B8C", "meter",
            Controls: [],
            Measures: [
                Facet("current_summ_delivered", "Index total", "readonly", Unit: "kWh"),
                Facet("power", "Puissance", "readonly", Unit: "W"),
                Facet("apparent_power", "Puissance apparente", "readonly", Unit: "VA"),
                Facet("active_register_tier_delivered", "Tarif Tempo", "readonly")
            ],
            Settings: [],
            Stats: ["tempo_day", "tempo_month"],
            Events: ["tier_changed"],
            Scenario: [
                Slot("device.changed", "Conso ou tarif change", "trigger", "active_register_tier_delivered"),
                Slot("device.value", "Seuil de puissance", "condition", "apparent_power", "3000")
            ]),
        new(Remote, "Télécommande", "#6E6670", "remote",
            Controls: [],
            Measures: [],
            Settings: [],
            Stats: [],
            Events: ["button_press", "action"],
            Scenario: [
                Slot("device.changed", "Bouton pressé", "trigger", "action")
            ]),
        new(Lock, "Serrure", "#6E6670", "lock",
            Controls: [
                Facet("state", "Verrouillage", "enum", Write: true, Values: ["LOCK", "UNLOCK"]),
                Facet("lock_state", "État", "enum", Write: true)
            ],
            Measures: [
                Facet("battery", "Batterie", "readonly", Unit: "%"),
                Facet("battery_low", "Batterie faible", "readonly")
            ],
            Settings: [
                Facet("pin_code", "Code PIN", "text", Write: true)
            ],
            Stats: [],
            Events: ["lock_changed"],
            Scenario: [
                Slot("device.changed", "La serrure change", "trigger", "state"),
                Slot("device.set", "Verrouiller / déverrouiller", "action", "state", "\"LOCK\"")
            ]),
        new(Fan, "Ventilateur", "#6B8CAE", "fan",
            Controls: [
                Facet("state", "Marche / arrêt", "toggle", Write: true, Values: ["ON", "OFF"]),
                Facet("fan_mode", "Mode", "enum", Write: true),
                Facet("mode", "Mode", "enum", Write: true),
                Facet("percentage", "Vitesse", "range", Unit: "%", Minimum: 0, Maximum: 100, Step: 1, Write: true)
            ],
            Measures: [],
            Settings: [],
            Stats: [],
            Events: ["state_changed"],
            Scenario: [
                Slot("device.changed", "Le ventilateur change", "trigger", "state"),
                Slot("device.set", "Commander le ventilateur", "action", "state", "\"ON\"")
            ]),
        new(Siren, "Sirène", "#D4784A", "siren",
            Controls: [
                Facet("warning", "Alarme", "enum", Write: true),
                Facet("alarm", "Alarme", "toggle", Write: true),
                Facet("siren_state", "Sirène", "toggle", Write: true)
            ],
            Measures: [
                Facet("battery", "Batterie", "readonly", Unit: "%")
            ],
            Settings: [
                Facet("duration", "Durée", "range", Unit: "s", Write: true),
                Facet("volume", "Volume", "enum", Write: true),
                Facet("mode", "Mode", "enum", Write: true)
            ],
            Stats: [],
            Events: ["alarm_changed"],
            Scenario: [
                Slot("device.changed", "Alarme", "trigger", "alarm"),
                Slot("device.set", "Déclencher / arrêter", "action", "warning")
            ]),
        new(Contact, "Contact porte / fenêtre", "#6B8CAE", "sensor",
            Controls: [],
            Measures: [
                Facet("contact", "Contact", "readonly"),
                Facet("battery", "Batterie", "readonly", Unit: "%"),
                Facet("battery_low", "Batterie faible", "readonly"),
                Facet("tamper", "Sabotage", "readonly")
            ],
            Settings: [],
            Stats: [],
            Events: ["contact_changed"],
            Scenario: [
                Slot("device.changed", "Ouverture / fermeture", "trigger", "contact"),
                Slot("device.value", "Contact", "condition", "contact", "false")
            ]),
        new(WaterLeak, "Détecteur de fuite", "#3DB8A8", "sensor",
            Controls: [],
            Measures: [
                Facet("water_leak", "Fuite", "readonly"),
                Facet("battery", "Batterie", "readonly", Unit: "%"),
                Facet("battery_low", "Batterie faible", "readonly"),
                Facet("tamper", "Sabotage", "readonly")
            ],
            Settings: [],
            Stats: [],
            Events: ["leak_changed"],
            Scenario: [
                Slot("device.changed", "Fuite détectée", "trigger", "water_leak", "true"),
                Slot("device.value", "État fuite", "condition", "water_leak", "true")
            ]),
        new(Smoke, "Détecteur de fumée", "#D4784A", "sensor",
            Controls: [],
            Measures: [
                Facet("smoke", "Fumée", "readonly"),
                Facet("gas", "Gaz", "readonly"),
                Facet("carbon_monoxide", "Monoxyde de carbone", "readonly"),
                Facet("battery", "Batterie", "readonly", Unit: "%"),
                Facet("battery_low", "Batterie faible", "readonly"),
                Facet("tamper", "Sabotage", "readonly")
            ],
            Settings: [],
            Stats: [],
            Events: ["smoke_changed"],
            Scenario: [
                Slot("device.changed", "Fumée / gaz détecté", "trigger", "smoke", "true"),
                Slot("device.value", "État fumée", "condition", "smoke", "true")
            ]),
        new(AirQuality, "Qualité de l’air", "#3DB8A8", "sensor",
            Controls: [],
            Measures: [
                Facet("co2", "CO₂", "readonly", Unit: "ppm"),
                Facet("voc", "COV", "readonly"),
                Facet("pm25", "PM2.5", "readonly", Unit: "µg/m³"),
                Facet("pm10", "PM10", "readonly", Unit: "µg/m³"),
                Facet("formaldehyde", "Formaldéhyde", "readonly"),
                Facet("temperature", "Température", "readonly", Unit: "°C"),
                Facet("humidity", "Humidité", "readonly", Unit: "%")
            ],
            Settings: [],
            Stats: [],
            Events: ["measure_changed"],
            Scenario: [
                Slot("device.changed", "Une mesure change", "trigger", "co2"),
                Slot("device.value", "Seuil CO₂", "condition", "co2", "1000")
            ]),
        new(Generic, "Appareil", "#9A7B8C", "generic",
            Controls: [],
            Measures: [],
            Settings: [],
            Stats: [],
            Events: ["state_changed"],
            Scenario: [
                Slot("device.changed", "L’appareil change", "trigger"),
                Slot("device.set", "Commander l’appareil", "action", "state")
            ]),
        new(Unverified, "À vérifier", "#C4A574", "generic",
            Controls: [],
            Measures: [],
            Settings: [],
            Stats: [],
            Events: [],
            Scenario: [])
    ];

    public static DeviceTypeDefinition Get(string id) =>
        All.FirstOrDefault(t => t.Id == id) ?? All.First(t => t.Id == Generic);

    public static string LabelForProperty(string property) => property switch
    {
        "state" => "État",
        "brightness" => "Luminosité",
        "color_temp" => "Chaleur de blanc",
        "color" => "Couleur",
        "position" => "Ouverture",
        "tilt" => "Lames",
        "temperature" or "local_temperature" => "Température",
        "humidity" => "Humidité",
        "pressure" => "Pression",
        "illuminance" => "Luminosité",
        "occupancy" or "presence" => "Présence",
        "power" => "Puissance",
        "energy" => "Énergie",
        "battery" => "Batterie",
        "battery_low" => "Batterie faible",
        "fading_time" => "Délai d’absence",
        "detection_distance" or "detection_range" => "Distance",
        "motion_detection_sensitivity" => "Sensibilité mouvement",
        "static_detection_sensitivity" => "Sensibilité présence",
        _ when LedIndicatorCatalog.IsLedProperty(property) => LedIndicatorCatalog.Label(property),
        "anti_interference" => "Anti-interférences",
        "power_on_behavior" or "power_outage_memory" => "Après une coupure",
        "current_summ_delivered" => "Index total",
        "apparent_power" => "Puissance apparente",
        "rms_current" => "Courant",
        "active_register_tier_delivered" => "Tarif Tempo",
        "system_mode" => "Mode",
        "occupied_heating_setpoint" or "current_heating_setpoint" => "Consigne chauffage",
        "occupied_cooling_setpoint" => "Consigne froid",
        "running_state" => "État de marche",
        "fan_mode" => "Mode ventilateur",
        "percentage" => "Vitesse",
        "lock_state" => "Verrouillage",
        "contact" => "Contact",
        "water_leak" => "Fuite d’eau",
        "smoke" => "Fumée",
        "gas" => "Gaz",
        "carbon_monoxide" => "Monoxyde de carbone",
        "co2" => "CO₂",
        "voc" => "COV",
        "pm25" => "PM2.5",
        "pm10" => "PM10",
        "warning" or "alarm" or "siren_state" => "Alarme",
        "tamper" => "Sabotage",
        "child_lock" => "Sécurité enfant",
        "preset" => "Préréglage",
        _ when property.StartsWith("current_tier", StringComparison.Ordinal) && property.EndsWith("_summ_delivered", StringComparison.Ordinal)
            => "Index Tempo",
        _ => property.Replace('_', ' ')
    };

    private static DeviceFacet Facet(string property, string label, string ui, string? Unit = null,
        double? Minimum = null, double? Maximum = null, double? Step = null,
        IReadOnlyList<string>? Values = null, bool Write = false, bool Read = true) =>
        new(property, label, ui, Unit, Minimum, Maximum, Step, Values, Write, Read);

    private static ScenarioCapability Slot(string kind, string label, string slot, string? property = null, string? defaultValue = null) =>
        new(kind, label, slot, property, defaultValue);
}

/// <summary>Profil résolu pour un appareil concret (type + facettes disponibles + résumé).</summary>
public sealed record ResolvedDeviceProfile(
    string DeviceId,
    string Name,
    string TypeId,
    string TypeLabel,
    string Accent,
    string Icon,
    string Summary,
    string Availability,
    bool HideFromHome,
    string? Role,
    IReadOnlyList<ResolvedFacet> Controls,
    IReadOnlyList<ResolvedFacet> Measures,
    IReadOnlyList<ResolvedFacet> Settings,
    IReadOnlyList<string> Stats,
    IReadOnlyList<string> Events,
    IReadOnlyList<ScenarioCapability> Scenario,
    JsonElement State,
    JsonElement? Schedule = null,
    string? ScheduleId = null,
    bool NeedsReview = false,
    IReadOnlyList<ScenarioSlotOption>? ScenarioOptions = null,
    IReadOnlyList<UnsupportedControl>? UnsupportedControls = null);

public sealed record ResolvedFacet(
    string Property,
    string Label,
    string Ui,
    string? Unit,
    double? Minimum,
    double? Maximum,
    double? Step,
    IReadOnlyList<string>? Values,
    bool Write,
    JsonElement? Value);

public static class DeviceProfileResolver
{
    public static string ResolveTypeId(Device device, string? role, JsonElement state)
    {
        // Rôle manuel prioritaire ; sinon type découvert à la réconciliation (catalogue modèles) ;
        // sinon re-classification locale (exposes/caps) ; sinon heuristique d’état.
        var classified = DeviceClassifier.Classify(
            device.Capabilities ?? [],
            exposeTypes: [],
            manualRole: role);

        // Radars : le rôle historique « sensor » ne doit PAS écraser Presence
        // (sinon les réglages Distance / Sensibilité sortent du catalogue Presence).
        if (LooksLikePresenceRadar(device, state))
            return DeviceTypeCatalog.Presence;

        if (!string.IsNullOrWhiteSpace(role) && DeviceClassifier.FromManualRole(role) is not null)
            return classified.TypeId;
        if (!string.IsNullOrWhiteSpace(device.DiscoveredTypeId))
            return device.DiscoveredTypeId!;
        if (classified.TypeId is not (DeviceTypeCatalog.Unverified or DeviceTypeCatalog.Generic))
            return classified.TypeId;

        if (Has(state, "current_tier1_summ_delivered") || Has(state, "current_summ_delivered") && LooksLikeMeter(state))
            return DeviceTypeCatalog.Meter;
        if (Has(state, "brightness") || Has(state, "color_temp") || Has(state, "color"))
            return DeviceTypeCatalog.Light;
        if (Has(state, "position") || Has(state, "tilt") || IsCoverState(state))
            return DeviceTypeCatalog.Cover;
        if (Has(state, "occupancy") || Has(state, "presence"))
        {
            if (!Has(state, "temperature") || HasWritablePresenceSettings(device))
                return DeviceTypeCatalog.Presence;
            return DeviceTypeCatalog.ClimateSensor;
        }
        if (Has(state, "temperature") || Has(state, "humidity") || Has(state, "illuminance"))
            return DeviceTypeCatalog.ClimateSensor;
        if (role == "sensor") return DeviceTypeCatalog.ClimateSensor;
        // ON/OFF nu sans découverte fiable → À vérifier (pas Switch inventé).
        if (IsOnOff(state) && (device.Capabilities is null || device.Capabilities.Count == 0))
            return DeviceTypeCatalog.Unverified;
        return classified.TypeId;
    }

    /// <summary>
    /// Radar mmWave / présence avec réglages Z2M (distance, sensibilité, délai…),
    /// même si l’assignment.role vaut encore « sensor ».
    /// </summary>
    private static bool LooksLikePresenceRadar(Device device, JsonElement state)
    {
        if (string.Equals(device.DiscoveredTypeId, DeviceTypeCatalog.Presence, StringComparison.Ordinal))
            return true;
        if (HasWritablePresenceSettings(device))
            return true;
        var hasPresence = Has(state, "occupancy") || Has(state, "presence") ||
            device.Capabilities?.Any(c => c.Property is "occupancy" or "presence") == true;
        return hasPresence && HasWritablePresenceSettings(device);
    }

    public static ResolvedDeviceProfile Resolve(Device device, string? role = null, bool closureScale = true)
    {
        using var doc = ParseState(device.State);
        var state = doc.RootElement.Clone();
        var typeId = ResolveTypeId(device, role, state);
        var def = DeviceTypeCatalog.Get(typeId);
        var props = PropertySet(device, state);
        // Les volets utilisent toujours la convention CoverSemantics (rouleau Z2M ↔ ouverture).
        var useCoverScale = typeId == DeviceTypeCatalog.Cover || closureScale;

        var controls = FilterFacets(def.Controls, props, state, device, typeId, useCoverScale: useCoverScale);
        var measures = FilterFacets(def.Measures, props, state, device, typeId);
        // Index Tempo dynamiques pour Linky
        if (typeId == DeviceTypeCatalog.Meter)
        {
            var extra = new List<ResolvedFacet>(measures);
            foreach (var p in props.Where(p => p.StartsWith("current_tier", StringComparison.Ordinal) && p.EndsWith("_summ_delivered", StringComparison.Ordinal)))
            {
                if (extra.Any(f => f.Property == p)) continue;
                extra.Add(new ResolvedFacet(p, DeviceTypeCatalog.LabelForProperty(p), "readonly", "kWh", null, null, null, null, false, GetValue(state, p)));
            }
            measures = extra;
        }

        var settings = FilterFacets(def.Settings, props, state, device, typeId, includeVirtual: true);

        // Mesures génériques : propriétés en lecture déclarées par les exposes, hors catalogue de type.
        foreach (var cap in device.Capabilities ?? [])
        {
            if (cap.CanWrite) continue;
            if (IsNoiseProperty(cap.Property)) continue;
            if (cap.Property is "action" or "click" or "button") continue;
            if (controls.Any(c => c.Property == cap.Property) || measures.Any(m => m.Property == cap.Property) ||
                settings.Any(s => s.Property == cap.Property))
                continue;
            measures = measures.Append(new ResolvedFacet(
                cap.Property, DeviceTypeCatalog.LabelForProperty(cap.Property),
                UiForCapability(cap, write: false),
                cap.Unit, cap.Minimum, cap.Maximum, cap.Step, cap.Values?.ToArray(), false,
                GetValue(state, cap.Property))).ToList();
        }

        // Réglages / commandes wrables non listés — rendu générique sûr (uniquement CanWrite).
        foreach (var cap in device.Capabilities ?? [])
        {
            if (!cap.CanWrite) continue;
            if (controls.Any(c => c.Property == cap.Property) || settings.Any(s => s.Property == cap.Property)) continue;
            if (cap.Property is "state" or "brightness" or "color_temp" or "color" or "position" or "tilt" or "power_schedule") continue;
            var facet = new ResolvedFacet(
                cap.Property, DeviceTypeCatalog.LabelForProperty(cap.Property),
                UiForCapability(cap, write: true),
                cap.Unit, cap.Minimum, cap.Maximum, cap.Step, cap.Values?.ToArray(), true, GetValue(state, cap.Property));
            // Actionneurs primaires (consigne, lock, fan…) → contrôles ; le reste → réglages.
            if (IsPrimaryActuator(cap.Property))
                controls = controls.Append(facet).ToList();
            else
                settings = settings.Append(facet).ToList();
        }

        var scenario = def.Scenario
            .Where(s => s.Property is null || props.Contains(s.Property) || s.Slot == "action")
            .ToList();

        // Commandes : uniquement facettes wrables réellement déclarées dans capabilities.
        // Type « À vérifier » / inconnu sans caps → pas de contrôles inventés.
        if (typeId == DeviceTypeCatalog.Unverified && (device.Capabilities is null || device.Capabilities.Count == 0))
            controls = [];
        else if (device.Capabilities is { Count: > 0 })
            controls = controls.Where(c =>
                c.Property == "power_schedule" ||
                device.Capabilities.Any(cap => cap.Property == c.Property && cap.CanWrite)).ToList();

        var needsReview = (device.NeedsReview || typeId == DeviceTypeCatalog.Unverified) &&
                          string.IsNullOrWhiteSpace(role);

        var profile = new ResolvedDeviceProfile(
            device.Id,
            device.Name,
            typeId,
            def.Label,
            def.Accent,
            def.Icon,
            BuildSummary(typeId, device, state, useCoverScale),
            device.Availability,
            typeId == DeviceTypeCatalog.Remote,
            role,
            controls,
            measures,
            settings,
            def.Stats,
            def.Events,
            scenario,
            state,
            NeedsReview: needsReview);

        var (scenarioOptions, unsupported) = DeviceInteractionBuilder.Build(profile, device.Capabilities);
        return profile with
        {
            ScenarioOptions = scenarioOptions,
            UnsupportedControls = unsupported
        };
    }

    private static IReadOnlyList<ResolvedFacet> FilterFacets(
        IReadOnlyList<DeviceFacet> facets, HashSet<string> props, JsonElement state, Device device, string typeId,
        bool includeVirtual = false, bool useCoverScale = false)
    {
        var list = new List<ResolvedFacet>();
        foreach (var f in facets)
        {
            if (f.Ui == "schedule" && includeVirtual)
            {
                list.Add(new ResolvedFacet(f.Property, f.Label, f.Ui, f.Unit, f.Minimum, f.Maximum, f.Step, f.Values, f.Write, null));
                continue;
            }
            var present = props.Contains(f.Property) ||
                (f.Property == "state" && (typeId is DeviceTypeCatalog.Light or DeviceTypeCatalog.Switch or DeviceTypeCatalog.Cover) && (props.Contains("state") || props.Contains("brightness") || props.Contains("position"))) ||
                (f.Property == "brightness" && props.Contains("brightness")) ||
                (f.Property == "occupancy" && (props.Contains("occupancy") || props.Contains("presence")));
            var writableCap = device.Capabilities?.FirstOrDefault(c => c.Property == f.Property && c.CanWrite);
            if (f.Write && device.Capabilities is { Count: > 0 } && writableCap is null && f.Property != "power_schedule")
            {
                // Ne pas proposer en commande une propriété seulement lisible (ex. lock_state).
                if (f.Property != "state" || typeId is not (DeviceTypeCatalog.Light or DeviceTypeCatalog.Switch or DeviceTypeCatalog.Cover or DeviceTypeCatalog.Lock or DeviceTypeCatalog.Fan))
                    continue;
                if (writableCap is null && f.Property == "state" &&
                    device.Capabilities.All(c => c.Property != "state" || !c.CanWrite))
                    continue;
            }
            if (!present && f.Write)
            {
                if (writableCap is null && f.Property != "state") continue;
                if (writableCap is null && f.Property == "state" && typeId is not (DeviceTypeCatalog.Light or DeviceTypeCatalog.Switch or DeviceTypeCatalog.Cover or DeviceTypeCatalog.Lock or DeviceTypeCatalog.Fan))
                    continue;
            }
            else if (!present) continue;

            var ui = f.Ui;
            var min = f.Minimum;
            var max = f.Maximum;
            var step = f.Step;
            var unit = f.Unit;
            var values = f.Values;
            var capMatch = device.Capabilities?.FirstOrDefault(c => c.Property == f.Property);
            if (capMatch is not null)
            {
                min ??= capMatch.Minimum;
                max ??= capMatch.Maximum;
                step ??= capMatch.Step;
                unit ??= capMatch.Unit;
                values ??= capMatch.Values?.ToArray();
                // Voyant : respecter le type Z2M (binary ON/OFF vs enum de modes).
                if (LedIndicatorCatalog.IsLedProperty(f.Property))
                    ui = UiForCapability(capMatch, write: f.Write);
            }
            // luminosité Zigbee 0–254 exposée en %
            if (f.Property == "brightness")
            {
                ui = "range";
                min = 0; max = 100; step = 1; unit = "%";
            }
            JsonElement? value = GetValue(state, f.Property);
            // Volet : exposer le % d’ouverture (humain), pas le déploiement Z2M
            if (useCoverScale && f.Property == "position" && CoverSemantics.TryReadRoller(state, out var roller))
                value = JsonSerializer.SerializeToElement(CoverSemantics.ToOpenPercent(roller)!);
            list.Add(new ResolvedFacet(f.Property, f.Label, ui, unit, min, max, step, values, f.Write, value));
        }
        return list;
    }

    private static string BuildSummary(string typeId, Device device, JsonElement state, bool useCoverScale)
    {
        if (device.Availability == "offline")
        {
            if (typeId == DeviceTypeCatalog.Light)
            {
                var on = Str(state, "state");
                if (on == "ON") return "Hors ligne · Allumée";
                if (on == "OFF") return "Hors ligne · Éteinte";
            }
            return "Hors ligne";
        }
        var parts = new List<string>();
        switch (typeId)
        {
            case DeviceTypeCatalog.Light:
                if (Str(state, "state") == "ON") parts.Add("Allumée");
                if (Str(state, "state") == "OFF") parts.Add("Éteinte");
                if (state.TryGetProperty("brightness", out var br) && br.TryGetDouble(out var b))
                    parts.Add($"{(int)Math.Round(Math.Clamp(b, 0, 254) / 254.0 * 100)} %");
                break;
            case DeviceTypeCatalog.Switch:
                if (Str(state, "state") == "ON") parts.Add("Allumée");
                if (Str(state, "state") == "OFF") parts.Add("Éteinte");
                if (state.TryGetProperty("power", out var pw) && pw.TryGetDouble(out var watts))
                    parts.Add($"{Format(watts)} W");
                break;
            case DeviceTypeCatalog.Cover:
            {
                int? roller = CoverSemantics.TryReadRoller(state, out var r) ? r : null;
                var openPct = CoverSemantics.ToOpenPercent(roller);
                var st = useCoverScale
                    ? CoverSemantics.StateFromRoller(roller)
                    : Str(state, "state");
                if (st == "OPEN") parts.Add("Ouvert");
                else if (st == "CLOSE") parts.Add("Fermé");
                else if (st == "PARTIAL") parts.Add("Partiellement ouvert");
                else if (!string.IsNullOrEmpty(st)) parts.Add(st);
                if (openPct is not null) parts.Add($"{openPct} %");
                break;
            }
            case DeviceTypeCatalog.Unverified:
                parts.Add("À vérifier");
                break;
            case DeviceTypeCatalog.ClimateSensor:
                if (state.TryGetProperty("temperature", out var t) && t.TryGetDouble(out var tv)) parts.Add($"{Format(tv)} °C");
                if (state.TryGetProperty("humidity", out var h) && h.TryGetDouble(out var hv)) parts.Add($"{Format(hv)} %");
                if (state.TryGetProperty("illuminance", out var lx) && lx.TryGetDouble(out var lxv)) parts.Add($"{Format(lxv)} lx");
                break;
            case DeviceTypeCatalog.Thermostat:
                if (state.TryGetProperty("local_temperature", out var lt) && lt.TryGetDouble(out var ltv)) parts.Add($"{Format(ltv)} °C");
                else if (state.TryGetProperty("temperature", out var tt) && tt.TryGetDouble(out var ttv)) parts.Add($"{Format(ttv)} °C");
                if (state.TryGetProperty("occupied_heating_setpoint", out var sp) && sp.TryGetDouble(out var spv))
                    parts.Add($"consigne {Format(spv)} °C");
                else if (state.TryGetProperty("current_heating_setpoint", out var sp2) && sp2.TryGetDouble(out var sp2v))
                    parts.Add($"consigne {Format(sp2v)} °C");
                if (Str(state, "system_mode") is { } mode) parts.Add(mode);
                break;
            case DeviceTypeCatalog.Presence:
                if (Bool(state, "occupancy") == true || Bool(state, "presence") == true) parts.Add("Présence");
                else if (Bool(state, "occupancy") == false || Bool(state, "presence") == false) parts.Add("Libre");
                if (state.TryGetProperty("illuminance", out var il) && il.TryGetDouble(out var ilv)) parts.Add($"{Format(ilv)} lx");
                break;
            case DeviceTypeCatalog.Meter:
                if (state.TryGetProperty("active_register_tier_delivered", out var tier))
                    parts.Add(tier.ToString().Trim('"'));
                else parts.Add("Compteur");
                break;
            case DeviceTypeCatalog.Remote:
                parts.Add("Télécommande");
                break;
            case DeviceTypeCatalog.Lock:
                parts.Add(Str(state, "state") ?? Str(state, "lock_state") ?? "Serrure");
                break;
            case DeviceTypeCatalog.Fan:
                if (Str(state, "state") == "ON") parts.Add("Allumé");
                else if (Str(state, "state") == "OFF") parts.Add("Éteint");
                if (Str(state, "fan_mode") is { } fm) parts.Add(fm);
                break;
            case DeviceTypeCatalog.Contact:
                if (Bool(state, "contact") == true) parts.Add("Fermé");
                else if (Bool(state, "contact") == false) parts.Add("Ouvert");
                break;
            case DeviceTypeCatalog.WaterLeak:
                if (Bool(state, "water_leak") == true) parts.Add("Fuite");
                else if (Bool(state, "water_leak") == false) parts.Add("Sec");
                break;
            case DeviceTypeCatalog.Smoke:
                if (Bool(state, "smoke") == true) parts.Add("Fumée");
                else if (Bool(state, "gas") == true) parts.Add("Gaz");
                else parts.Add("OK");
                break;
            case DeviceTypeCatalog.AirQuality:
                if (state.TryGetProperty("co2", out var co2) && co2.TryGetDouble(out var co2v)) parts.Add($"{Format(co2v)} ppm");
                if (state.TryGetProperty("pm25", out var pm) && pm.TryGetDouble(out var pmv)) parts.Add($"PM2.5 {Format(pmv)}");
                break;
            case DeviceTypeCatalog.Siren:
                parts.Add(Str(state, "alarm") ?? Str(state, "warning") ?? "Sirène");
                break;
            default:
                if (state.TryGetProperty("state", out var s)) parts.Add(s.ToString().Trim('"'));
                break;
        }
        return parts.Count == 0 ? DeviceTypeCatalog.Get(typeId).Label : string.Join(" · ", parts);
    }

    private static HashSet<string> PropertySet(Device device, JsonElement state)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (state.ValueKind == JsonValueKind.Object)
            foreach (var p in state.EnumerateObject()) set.Add(p.Name);
        foreach (var c in device.Capabilities ?? []) set.Add(c.Property);
        return set;
    }

    private static JsonDocument ParseState(string state)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(state) ? "{}" : state); }
        catch { return JsonDocument.Parse("{}"); }
    }

    private static bool Has(JsonElement state, string name) =>
        state.ValueKind == JsonValueKind.Object && state.TryGetProperty(name, out _);

    private static bool LooksLikeMeter(JsonElement state) =>
        Has(state, "active_register_tier_delivered") ||
        Enumerable.Range(1, 6).Any(i => Has(state, $"current_tier{i}_summ_delivered"));

    private static bool IsCoverState(JsonElement state)
    {
        var s = Str(state, "state");
        return s is "OPEN" or "CLOSE" or "STOP";
    }

    private static bool IsOnOff(JsonElement state)
    {
        var s = Str(state, "state");
        return s is "ON" or "OFF";
    }

    private static bool HasWritablePresenceSettings(Device device) =>
        device.Capabilities?.Any(c => c.CanWrite && c.Property is "fading_time" or "detection_distance" or "detection_range"
            or "motion_detection_sensitivity" or "static_detection_sensitivity") == true;

    private static bool IsNoiseProperty(string property) =>
        property is "linkquality" or "update" or "update_available" or "update_state"
            or "device_temperature" or "last_seen";

    private static bool IsPrimaryActuator(string property) =>
        property is "occupied_heating_setpoint" or "current_heating_setpoint" or "occupied_cooling_setpoint"
            or "system_mode" or "lock_state" or "fan_mode" or "percentage"
            or "warning" or "alarm" or "siren_state" or "preset" or "color";

    private static string UiForCapability(DeviceCapability cap, bool write) =>
        cap.Type switch
        {
            "binary" => "toggle",
            "enum" => "enum",
            "numeric" => write ? "range" : "readonly",
            "text" => write ? "text" : "readonly",
            "composite" when cap.Property == "color" => "color",
            "composite" when cap.Property == "warning" =>
                cap.Values is { Count: > 0 } ? "enum" : "enum",
            _ when cap.Values is { Count: > 0 } => "enum",
            _ => write ? "range" : "readonly"
        };

    private static string? Str(JsonElement state, string name) =>
        state.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool? Bool(JsonElement state, string name)
    {
        if (!state.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static JsonElement? GetValue(JsonElement state, string name) =>
        state.TryGetProperty(name, out var v) ? v.Clone() : null;

    private static string Format(double v) => Math.Abs(v % 1) < 0.05 ? ((int)Math.Round(v)).ToString() : v.ToString("0.0");
}
