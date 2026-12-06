package fr.homedomotic.mobile.device

import fr.homedomotic.mobile.Device
import org.json.JSONArray
import org.json.JSONObject

data class CapabilityView(
    val property: String,
    val type: String,
    val canRead: Boolean,
    val canWrite: Boolean,
    val minimum: Double?,
    val maximum: Double?,
    val step: Double?,
    val unit: String?,
    val values: List<String>,
    val raw: JSONObject
)

/** Libellés FR pour exposes Zigbee (radars présence, etc.). */
fun capabilityLabel(property: String): String = when (property) {
    "fading_time" -> "Délai d’absence"
    "detection_distance", "detection_range" -> "Distance"
    "motion_detection_sensitivity", "motion_sensitivity" -> "Sensibilité mouvement"
    "static_detection_sensitivity" -> "Sensibilité présence"
    "sensitivity" -> "Sensibilité"
    "indicator", "led_indicator", "indicator_mode", "backlight_mode",
    "backlight", "backlight_switch", "backlight_onoff", "switch_backlight",
    "led_enable", "led_control", "led_state", "light_indicator", "status_led", "led_mode" -> "Voyant"
    "led_disabled_night" -> "Voyant la nuit"
    "led_in_dark" -> "Voyant dans le noir"
    "led_if_on" -> "Voyant quand allumée"
    "power_outage_indicator" -> "Voyant après coupure"
    "anti_interference" -> "Anti-interférences"
    "power_on_behavior", "power_outage_memory" -> "Après une coupure"
    else -> property.replace('_', ' ').replaceFirstChar { it.uppercase() }
}

/** Libellés FR des valeurs enum Z2M (voyant prise, etc.). */
fun capabilityValueLabel(property: String, value: String): String {
    val ledProps = setOf(
        "indicator_mode", "backlight_mode", "led_control", "status_led", "led_mode", "backlight"
    )
    if (property !in ledProps) return value
    return when (value) {
        "off", "OFF", "none", "disabled", "always_disabled", "led_off", "disable" -> "Toujours éteint"
        "on", "ON", "enabled", "enable", "led_on" -> "Toujours allumé"
        "on/off", "switch" -> "Allumé quand la prise est allumée"
        "off/on" -> "Allumé quand éteinte"
        "relay" -> "Suit la prise"
        "pos" -> "Suit le bouton"
        "low", "micro light" -> "Faible"
        "medium", "medium light" -> "Moyen"
        "high", "high light" -> "Fort"
        "normal", "normal_mode" -> "Normal"
        "inverted" -> "Inversé"
        "power" -> "Selon la puissance"
        "silence" -> "Silence"
        "status" -> "État"
        else -> value
    }
}

private val capabilitySortOrder = listOf(
    "detection_distance", "detection_range", "fading_time",
    "motion_detection_sensitivity", "motion_sensitivity",
    "static_detection_sensitivity", "sensitivity",
    "indicator", "led_indicator", "indicator_mode", "backlight_mode",
    "backlight", "backlight_switch", "backlight_onoff", "switch_backlight",
    "led_enable", "led_control", "led_state", "light_indicator", "status_led", "led_mode",
    "led_disabled_night", "led_in_dark", "led_if_on", "power_outage_indicator",
    "anti_interference"
)

fun List<CapabilityView>.sortedForUi(): List<CapabilityView> =
    sortedWith(compareBy<CapabilityView> {
        capabilitySortOrder.indexOf(it.property).let { index -> if (index < 0) 99 else index }
    }.thenBy { it.property })

fun formatCapabilityValue(property: String, value: Any?, unit: String?): String {
    if (value == null || value == JSONObject.NULL || value.toString().isBlank()) return "—"
    when (property) {
        "fading_time" -> {
            val s = value.toString().toDoubleOrNull()?.toInt() ?: return value.toString()
            return when {
                s >= 60 && s % 60 == 0 -> "${s / 60} min"
                s >= 60 -> "${s / 60} min ${s % 60} s"
                else -> "$s s"
            }
        }
        "detection_distance", "detection_range" -> {
            val n = value.toString().toDoubleOrNull()
            return if (n != null) {
                val text = if (n == n.toLong().toDouble()) n.toLong().toString() else "%.2f".format(n).trimEnd('0').trimEnd('.')
                "$text m"
            } else value.toString()
        }
    }
    val text = value.toString()
    return if (!unit.isNullOrBlank()) "$text $unit" else text
}

fun CapabilityView.uiRange(current: Double?): Pair<Float, Float> {
    var min = (minimum ?: 0.0).toFloat()
    var max = (maximum ?: 100.0).toFloat()
    if (property == "fading_time") {
        max = minOf(max, maxOf(600f, current?.toFloat() ?: 0f))
    }
    if (max <= min) max = min + 1f
    return min to max
}

fun Device.stateJson(): JSONObject =
    runCatching { JSONObject(state) }.getOrDefault(JSONObject())

fun JSONObject.capBool(vararg keys: String): Boolean =
    keys.any { has(it) && optBoolean(it) }

fun JSONObject.capString(vararg keys: String): String {
    keys.forEach { key -> if (has(key) && !isNull(key)) return optString(key) }
    return ""
}

fun JSONObject.capDouble(vararg keys: String): Double? {
    keys.forEach { key ->
        if (has(key) && !isNull(key)) {
            val value = optDouble(key, Double.NaN)
            if (!value.isNaN()) return value
        }
    }
    return null
}

fun parseCapabilities(array: JSONArray): List<CapabilityView> =
    (0 until array.length()).mapNotNull { index ->
        val item = array.optJSONObject(index) ?: return@mapNotNull null
        val property = item.capString("property", "Property")
        if (property.isBlank()) return@mapNotNull null
        val valuesArray = item.optJSONArray("values") ?: item.optJSONArray("Values")
        val values = (0 until (valuesArray?.length() ?: 0)).map { valuesArray!!.optString(it) }
        CapabilityView(
            property = property,
            type = item.capString("type", "Type").ifBlank { "unknown" },
            canRead = item.capBool("canRead", "CanRead"),
            canWrite = item.capBool("canWrite", "CanWrite"),
            minimum = item.capDouble("minimum", "Minimum"),
            maximum = item.capDouble("maximum", "Maximum"),
            step = item.capDouble("step", "Step"),
            unit = item.capString("unit", "Unit").ifBlank { null },
            values = values,
            raw = item
        )
    }

fun brightnessToPct(brightness: Int): Int =
    ((brightness.coerceIn(0, 254) / 254.0) * 100).toInt().coerceIn(0, 100)

fun pctToBrightness(pct: Int): Int =
    ((pct.coerceIn(0, 100) / 100.0) * 254).toInt().coerceIn(0, 254)

fun colorTempLabel(mired: Int): String = when {
    mired <= 200 -> "blanc froid"
    mired <= 280 -> "blanc neutre"
    mired <= 330 -> "blanc chaud"
    else -> "blanc très chaud"
}

/** Approximate hex from CIE xy (D65-ish). Good enough for UI tint. */
fun xyToHex(x: Double, y: Double): String? {
    if (y <= 0.0001) return null
    val Y = 1.0
    val X = (x / y) * Y
    val Z = ((1 - x - y) / y) * Y
    var r = X * 3.2406 + Y * -1.5372 + Z * -0.4986
    var g = X * -0.9689 + Y * 1.8758 + Z * 0.0415
    var b = X * 0.0557 + Y * -0.2040 + Z * 1.0570
    fun gamma(c: Double): Int {
        val v = if (c <= 0.0031308) 12.92 * c else 1.055 * Math.pow(c.coerceAtLeast(0.0), 1.0 / 2.4) - 0.055
        return (v.coerceIn(0.0, 1.0) * 255).toInt()
    }
    return String.format("#%02X%02X%02X", gamma(r), gamma(g), gamma(b))
}

fun miredToApproxHex(mired: Int): String {
    val t = ((370 - mired.coerceIn(153, 370)) / (370 - 153.0))
    val r = (255).toInt()
    val g = (180 + t * 50).toInt().coerceIn(0, 255)
    val b = (120 + t * 120).toInt().coerceIn(0, 255)
    return String.format("#%02X%02X%02X", r, g, b)
}

fun extractColorHex(state: JSONObject): String? {
    val color = state.optJSONObject("color") ?: return null
    val hex = color.optString("hex")
    if (Regex("#[0-9a-fA-F]{6}").matches(hex)) return hex.uppercase()
    if (color.has("x") && color.has("y")) return xyToHex(color.optDouble("x"), color.optDouble("y"))
    if (color.has("r") && color.has("g") && color.has("b"))
        return String.format("#%02X%02X%02X", color.optInt("r"), color.optInt("g"), color.optInt("b"))
    return null
}
