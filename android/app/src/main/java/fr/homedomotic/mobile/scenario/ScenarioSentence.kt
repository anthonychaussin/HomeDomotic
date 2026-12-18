package fr.homedomotic.mobile.scenario

import org.json.JSONObject
import kotlin.math.abs
import kotlin.math.roundToInt

/** Résolution des identifiants en noms lisibles. */
class Names(
    val device: (String) -> String? = { null },
    val room: (String) -> String? = { null },
    val network: (String) -> String? = { null },
)

/** Phrases en français générées depuis le catalogue (miroir de `web/src/scenarios/sentence.ts`). */
object ScenarioSentence {
    const val EVENT_DEVICE = "\$event"

    private val PROPERTY_LABELS = mapOf(
        "state" to "état", "occupancy" to "présence", "presence" to "présence", "contact" to "contact",
        "illuminance" to "luminosité", "illuminance_lux" to "luminosité", "temperature" to "température",
        "humidity" to "humidité", "brightness" to "luminosité", "color_temp" to "température de blanc",
        "position" to "ouverture", "battery" to "batterie", "action" to "bouton", "power" to "puissance",
        "occupied_heating_setpoint" to "consigne de chauffage", "water_leak" to "fuite d’eau",
        "smoke" to "fumée", "vibration" to "vibration",
    )

    val PROPERTY_UNITS = mapOf(
        "illuminance" to "lx", "illuminance_lux" to "lx", "temperature" to "°C", "humidity" to "%",
        "position" to "%", "battery" to "%", "power" to "W", "occupied_heating_setpoint" to "°C",
    )

    fun propertyLabel(property: String?): String =
        if (property.isNullOrEmpty()) "?" else PROPERTY_LABELS[property] ?: property.replace('_', ' ')

    fun binaryPhrase(property: String, value: Any?): String? {
        if (value !is Boolean && value != "ON" && value != "OFF") return null
        val on = value == true || value == "ON"
        return when (property) {
            "occupancy", "presence" -> if (on) "présence détectée" else "plus de présence"
            "contact" -> if (on) "fermé" else "ouvert"
            "state" -> if (on) "allumé" else "éteint"
            "water_leak" -> if (on) "fuite détectée" else "pas de fuite"
            "smoke" -> if (on) "fumée détectée" else "pas de fumée"
            "vibration" -> if (on) "vibration détectée" else "plus de vibration"
            else -> null
        }
    }

    fun valueLabel(value: Any?, unit: String? = null): String = when {
        value == true -> "oui"
        value == false -> "non"
        value == "ON" -> "allumé"
        value == "OFF" -> "éteint"
        value == "OPEN" -> "ouvert"
        value == "CLOSE" -> "fermé"
        value == null || value == JSONObject.NULL || value == "" -> "?"
        value is Number -> number(value) + (unit?.let { " $it" } ?: "")
        else -> value.toString() + (unit?.let { " $it" } ?: "")
    }

    private fun number(n: Number): String {
        val d = n.toDouble()
        return if (d == d.toLong().toDouble()) d.toLong().toString() else d.toString()
    }

    fun comparePhrase(catalog: ScenarioCatalog, step: JSONObject, unit: String? = null, label: String? = null): String {
        val property = step.optString("property")
        if (property.isEmpty()) return "mesure à choisir"
        val op = step.optString("operator", "eq").ifEmpty { "eq" }
        val value = step.opt("value")
        if (op == "eq") binaryPhrase(property, value)?.let { return it }
        return "${label ?: propertyLabel(property)} ${catalog.operatorLabel(op)} ${valueLabel(value, unit ?: PROPERTY_UNITS[property])}"
    }

    fun commandPhrase(step: JSONObject): String {
        val property = step.optString("property")
        val value = step.opt("value")
        if (property == "state") when (value) {
            "ON" -> return "allumer"; "OFF" -> return "éteindre"; "TOGGLE" -> return "inverser"
            "OPEN" -> return "ouvrir"; "CLOSE" -> return "fermer"; "STOP" -> return "arrêter"
        }
        if (property == "brightness" && value is Number) return "luminosité à ${(value.toDouble() / 254 * 100).roundToInt()} %"
        if (property == "position" && value is Number) return "ouvrir à ${number(value)} %"
        if (property == "color" && value is JSONObject && value.has("hex")) return "couleur ${value.optString("hex")}"
        return "${propertyLabel(property)} → ${valueLabel(value, PROPERTY_UNITS[property])}"
    }

    private fun nameOr(id: Any?, lookup: (String) -> String?, missing: String): String {
        if (id !is String || id.isEmpty()) return missing
        return lookup(id) ?: id
    }

    private fun formatField(catalog: ScenarioCatalog, field: StepField, step: JSONObject, names: Names): String {
        val value = step.readField(field)
        return when (field.type) {
            "device" -> if (value == EVENT_DEVICE) "l’appareil déclencheur" else nameOr(value, names.device, "un appareil ?")
            "room" -> nameOr(value, names.room, "une pièce ?")
            "network" -> nameOr(value, names.network, "un téléphone ?")
            "session" -> if (value is String && value.isNotEmpty()) "« ${value.take(8)} »" else "?"
            "compare" -> comparePhrase(catalog, step)
            "weatherCompare" -> {
                val p = field.properties?.firstOrNull { it.value == step.optString("property") }
                comparePhrase(catalog, step, p?.unit, p?.label?.let(::lowerFirst))
            }
            "command" -> commandPhrase(step)
            "awaitEvents" -> {
                val list = ScenarioModel.awaitTriggers(step).map { step(catalog, Section.TRIGGERS, it, names) }
                if (list.isEmpty()) "un événement ?" else list.joinToString(" ou ") { "« $it »" }
            }
            "number" -> if (value is Number) number(value) + (field.unit?.let { " $it" } ?: "") else "?"
            "level" -> if (value is Number) "${(value.toDouble() / 254 * 100).roundToInt()} %" else "?"
            "offset" -> if (value !is Number || value.toInt() == 0) "" else " ${if (value.toInt() > 0) "+" else "−"} ${abs(value.toInt())} min"
            "time" -> (value as? String)?.ifEmpty { null } ?: "?"
            "text" -> value as? String ?: ""
            "bool" -> if (value == true) field.trueText ?: "oui" else field.falseText ?: "non"
            "enum" -> catalog.enumOptions(field).firstOrNull { it.value == value?.toString() }?.label ?: value?.toString() ?: "?"
            else -> "?"
        }
    }

    private fun capitalize(t: String) = t.replaceFirstChar { it.uppercaseChar() }
    private fun lowerFirst(t: String) = t.replaceFirstChar { it.lowercaseChar() }
    private val placeholder = Regex("\\{(\\w+)\\}")

    /** Phrase d’une étape. `inline` : en milieu de phrase (jamais de minuscule forcée sur un nom). */
    fun step(catalog: ScenarioCatalog, section: Section, step: JSONObject, names: Names = Names(), inline: Boolean = false): String {
        val def = catalog.def(section, step.optString("kind"))
            ?: return "${if (inline) "é" else "É"}tape avancée « ${step.optString("kind", "?")} »"
        val template = if (inline && !def.sentence.startsWith("{")) lowerFirst(def.sentence) else def.sentence
        val text = placeholder.replace(template) { m ->
            def.fields.firstOrNull { it.key == m.groupValues[1] }?.let { formatField(catalog, it, step, names) } ?: ""
        }
        val clean = text.replace(Regex("\\s+"), " ").trim()
        if (!inline) return capitalize(clean)
        val lead = placeholder.find(def.sentence)?.takeIf { it.range.first == 0 }?.groupValues?.get(1)
        val leadType = lead?.let { key -> def.fields.firstOrNull { it.key == key }?.type }
        return if (leadType == "enum" || leadType == "bool") lowerFirst(clean) else clean
    }

    fun condition(catalog: ScenarioCatalog, c: JSONObject, names: Names = Names(), nested: Boolean = false, inline: Boolean = false): String =
        when (ScenarioModel.groupKind(c)) {
            "not" -> "${if (inline) "p" else "P"}as : ${condition(catalog, c.getJSONObject("not"), names, true, true)}"
            "leaf" -> step(catalog, Section.CONDITIONS, c, names, inline)
            else -> {
                val kind = ScenarioModel.groupKind(c)
                val parts = ScenarioModel.children(c).mapIndexed { i, child -> condition(catalog, child, names, true, inline || i > 0) }
                    .filter { it.isNotEmpty() }
                val joined = parts.joinToString(if (kind == "all") " et " else " ou ")
                if (nested && parts.size > 1) "($joined)" else joined
            }
        }

    fun summary(catalog: ScenarioCatalog, s: JSONObject, names: Names = Names()): String {
        val triggers = ScenarioModel.triggers(s).map { step(catalog, Section.TRIGGERS, it, names, true) }
        val shown = if (triggers.size > 3) triggers.take(2) + "${triggers.size - 2} autres déclencheurs" else triggers
        val whenPart = if (shown.isNotEmpty()) "Quand ${shown.joinToString(" ou ")}" else "Sans déclencheur"
        val cond = condition(catalog, ScenarioModel.conditions(s), names, false, true)
        val actions = ScenarioModel.actions(s).map { a ->
            val text = step(catalog, Section.ACTIONS, a, names, true)
            val guard = a.optJSONObject(ScenarioModel.whenKey(a))
            if (guard != null) "$text (si ${condition(catalog, guard, names, false, true)})" else text
        }
        val then = if (actions.isNotEmpty()) actions.joinToString(", puis ") else "ne rien faire"
        return "$whenPart${if (cond.isNotEmpty()) ", si $cond" else ""}, alors $then."
    }
}
