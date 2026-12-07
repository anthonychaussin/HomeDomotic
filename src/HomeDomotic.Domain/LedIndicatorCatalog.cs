namespace HomeDomotic.Domain;

/// <summary>
/// Propriétés Z2M de voyant / rétroéclairage (prises et interrupteurs).
/// Affichage UI uniquement si la capacité existe et <see cref="DeviceCapability.CanWrite"/>.
/// Ne jamais inventer une propriété absente des exposes.
/// </summary>
public static class LedIndicatorCatalog
{
    /// <summary>Propriétés reconnues comme réglage « Voyant » (herdsman plugs / switches).</summary>
    public static readonly HashSet<string> Properties = new(StringComparer.OrdinalIgnoreCase)
    {
        "indicator_mode",
        "led_indicator",
        "backlight_mode",
        "led_disabled_night",
        "power_outage_indicator",
        "indicator",
        "led_enable",
        "led_in_dark",
        "led_if_on",
        "backlight",
        "backlight_switch",
        "backlight_onoff",
        "switch_backlight",
        "led_control",
        "status_led",
        "led_state",
        "light_indicator",
        "led_mode",
    };

    public static bool IsLedProperty(string property) =>
        Properties.Contains(property);

    public static string Label(string property) => property switch
    {
        "led_disabled_night" => "Voyant la nuit",
        "led_in_dark" => "Voyant dans le noir",
        "led_if_on" => "Voyant quand allumée",
        "power_outage_indicator" => "Voyant après coupure",
        _ => "Voyant"
    };

    /// <summary>Libellés FR des valeurs Z2M — sans jargon technique.</summary>
    public static string ValueLabel(string value) => value switch
    {
        "off" or "OFF" or "none" or "disabled" or "always_disabled" or "led_off" or "disable" => "Toujours éteint",
        "on" or "ON" or "enabled" or "enable" or "led_on" => "Toujours allumé",
        "on/off" or "switch" => "Allumé quand la prise est allumée",
        "off/on" => "Allumé quand éteinte",
        "relay" => "Suit la prise",
        "pos" => "Suit le bouton",
        "low" or "micro light" => "Faible",
        "medium" or "medium light" => "Moyen",
        "high" or "high light" => "Fort",
        "normal" or "normal_mode" => "Normal",
        "inverted" => "Inversé",
        "power" => "Selon la puissance",
        "silence" => "Silence",
        "status" => "État",
        "disabled_if_no_errors" => "Éteint s’il n’y a pas d’erreur",
        "disabled_untill_reboot" or "disabled_until_reboot" => "Éteint jusqu’au redémarrage",
        "green_untill_reboot" or "green_until_reboot" => "Vert jusqu’au redémarrage",
        "red_untill_reboot" or "red_until_reboot" => "Rouge jusqu’au redémarrage",
        "true" => "Activé",
        "false" => "Désactivé",
        _ => value
    };

    /// <summary>Facettes catalogue pour le type prise — filtrées ensuite par caps wrables.</summary>
    public static IReadOnlyList<DeviceFacet> SwitchSettingsFacets()
    {
        var list = new List<DeviceFacet>
        {
            new("power_schedule", "Période d’allumage", "schedule", Write: true)
        };
        foreach (var p in Properties.OrderBy(x => x, StringComparer.Ordinal))
        {
            // UI réelle ajustée depuis le type d’expose (binary→toggle, enum→enum).
            var ui = p is "indicator_mode" or "led_control" or "status_led" or "led_mode" ? "enum" : "toggle";
            IReadOnlyList<string>? values = p == "indicator_mode"
                ? ["off", "off/on", "on/off", "on"]
                : null;
            list.Add(new DeviceFacet(p, Label(p), ui, Values: values, Write: true));
        }
        return list;
    }
}
