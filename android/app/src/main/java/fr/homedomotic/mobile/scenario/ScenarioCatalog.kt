package fr.homedomotic.mobile.scenario

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject

/**
 * Catalogue d’étapes partagé avec le web (`shared/scenario-steps.json` → assets).
 * Décrit chaque déclencheur / condition / action : libellé, phrase, champs et bornes.
 */
enum class Section(val key: String) { TRIGGERS("triggers"), CONDITIONS("conditions"), ACTIONS("actions") }

data class FieldOption(val value: String, val label: String, val unit: String? = null)

data class StepField(
    val key: String,
    val type: String,
    val label: String,
    val required: Boolean,
    val default: Any?,
    val min: Double?,
    val max: Double?,
    val unit: String?,
    val filterRole: String?,
    val filterCapability: String?,
    val allowEvent: Boolean,
    val options: List<FieldOption>?,
    val optionsRef: String?,
    val slot: String?,
    val trueText: String?,
    val falseText: String?,
    val aliases: List<String>,
    val kinds: List<String>?,
    val properties: List<FieldOption>?,
)

data class StepDef(
    val kind: String,
    val label: String,
    val icon: String,
    val group: String,
    val sentence: String,
    val fields: List<StepField>,
    val note: String?,
    val deprecated: Boolean,
)

class ScenarioCatalog(
    val operators: Map<String, Pair<String, String>>,
    private val sections: Map<Section, LinkedHashMap<String, StepDef>>,
    private val optionSets: Map<String, List<FieldOption>>,
) {
    fun defs(section: Section): Map<String, StepDef> = sections[section].orEmpty()
    fun def(section: Section, kind: String?): StepDef? = kind?.let { sections[section]?.get(it) }

    fun enumOptions(field: StepField): List<FieldOption> = when {
        field.options != null -> field.options
        field.optionsRef == "triggerKinds" -> defs(Section.TRIGGERS).values.map { FieldOption(it.kind, it.label) }
        field.optionsRef != null -> optionSets[field.optionsRef].orEmpty()
        else -> emptyList()
    }

    /** Kinds groupés pour un menu (ordre du catalogue). */
    fun grouped(section: Section, only: List<String>? = null): List<Pair<String, List<StepDef>>> =
        defs(section).values.filter { only == null || it.kind in only }.groupBy { it.group }.toList()

    fun operatorLabel(op: String): String = operators[op]?.first ?: op

    /** Nouvelle étape avec les valeurs par défaut du catalogue. */
    fun newStep(section: Section, kind: String, deviceId: String? = null, roomId: String? = null, networkDeviceId: String? = null): JSONObject {
        val step = JSONObject().put("kind", kind)
        val def = def(section, kind) ?: return step
        for (field in def.fields) {
            when (field.type) {
                "device" -> step.put(field.key, deviceId ?: "")
                "room" -> step.put(field.key, roomId ?: "")
                "network" -> step.put(field.key, networkDeviceId ?: "")
                "session" -> step.put(field.key, "")
                "compare" -> step.put("property", "").put("operator", "eq").put("value", true)
                "weatherCompare" -> step.put("property", field.properties?.firstOrNull()?.value ?: "temperature_2m").put("operator", "lt").put("value", 10)
                "command" -> step.put("property", "state").put("value", "ON")
                "awaitEvents" -> step.put("awaitKind", field.kinds?.firstOrNull() ?: "device.changed")
                    .put("deviceId", deviceId ?: "").put("property", "occupancy").put("operator", "eq").put("value", true)
                "number", "level", "offset" -> when {
                    field.default != null -> step.put(field.key, field.default)
                    field.required -> step.put(field.key, (field.min ?: 0.0).toInt())
                }
                "time" -> step.put(field.key, field.default ?: "12:00")
                "text" -> step.put(field.key, field.default ?: "")
                "bool" -> when {
                    field.default != null -> step.put(field.key, field.default)
                    field.required -> step.put(field.key, false)
                }
                "enum" -> (field.default ?: enumOptions(field).firstOrNull()?.value)?.let { step.put(field.key, it) }
            }
        }
        return step
    }

    companion object {
        @Volatile private var instance: ScenarioCatalog? = null

        fun get(): ScenarioCatalog? = instance

        fun ensureLoaded(context: Context): ScenarioCatalog? {
            instance?.let { return it }
            return runCatching {
                context.assets.open("scenario-steps.json").bufferedReader().use { parse(JSONObject(it.readText())) }
            }.getOrNull().also { instance = it }
        }

        fun parse(root: JSONObject): ScenarioCatalog {
            val ops = root.optJSONObject("operators")?.let { o ->
                o.keys().asSequence().associateWith { k -> o.getJSONObject(k).let { it.optString("label") to it.optString("symbol") } }
            }.orEmpty()
            val sections = Section.entries.associateWith { section ->
                val table = root.optJSONObject(section.key) ?: JSONObject()
                LinkedHashMap<String, StepDef>().also { map ->
                    table.keys().forEach { kind -> map[kind] = parseDef(kind, table.getJSONObject(kind)) }
                }
            }
            val sets = root.optJSONObject("optionSets")?.let { o -> o.keys().asSequence().associateWith { parseOptions(o.getJSONArray(it)).orEmpty() } }.orEmpty()
            return ScenarioCatalog(ops, sections, sets)
        }

        private fun parseOptions(array: JSONArray?): List<FieldOption>? = array?.let { a ->
            (0 until a.length()).map { i -> a.getJSONObject(i).let { FieldOption(it.get("value").toString(), it.optString("label"), it.optString("unit").ifBlank { null }) } }
        }

        private fun parseDef(kind: String, o: JSONObject): StepDef {
            val fields = o.optJSONArray("fields") ?: JSONArray()
            return StepDef(
                kind = kind,
                label = o.optString("label", kind),
                icon = o.optString("icon", "device"),
                group = o.optString("group", "Autres"),
                sentence = o.optString("sentence", kind),
                fields = (0 until fields.length()).map { parseField(fields.getJSONObject(it)) },
                note = o.optString("note").ifBlank { null },
                deprecated = o.optBoolean("deprecated"),
            )
        }

        private fun parseField(f: JSONObject): StepField {
            val filter = f.optJSONObject("filter")
            return StepField(
                key = f.getString("key"),
                type = f.getString("type"),
                label = f.optString("label"),
                required = f.optBoolean("required"),
                default = if (f.has("default")) f.get("default") else null,
                min = if (f.has("min")) f.getDouble("min") else null,
                max = if (f.has("max")) f.getDouble("max") else null,
                unit = f.optString("unit").ifBlank { null },
                filterRole = filter?.optString("role")?.ifBlank { null },
                filterCapability = filter?.optString("capability")?.ifBlank { null },
                allowEvent = f.optBoolean("allowEvent"),
                options = parseOptions(f.optJSONArray("options")),
                optionsRef = f.optString("optionsRef").ifBlank { null },
                slot = f.optString("slot").ifBlank { null },
                trueText = if (f.has("trueText")) f.getString("trueText") else null,
                falseText = if (f.has("falseText")) f.getString("falseText") else null,
                aliases = f.optJSONArray("aliases")?.let { a -> (0 until a.length()).map { a.getString(it) } }.orEmpty(),
                kinds = f.optJSONArray("kinds")?.let { a -> (0 until a.length()).map { a.getString(it) } },
                properties = parseOptions(f.optJSONArray("properties")),
            )
        }

        val ICONS = mapOf(
            "device" to "🔌", "clock" to "⏰", "sun" to "☀️", "sunset" to "🌇", "hand" to "✋", "arrive" to "🏠",
            "leave" to "🚪", "bulb" to "💡", "lux" to "🔆", "motion" to "🚶", "cover" to "🪟",
        )

        fun icon(def: StepDef?): String = def?.let { ICONS[it.icon] } ?: "⚙️"
    }
}

/** Lecture d’un champ en tenant compte des alias (`wait.delay` : `seconds` ou `minutes`). */
fun JSONObject.readField(field: StepField): Any? {
    if (has(field.key) && !isNull(field.key)) return get(field.key)
    for (alias in field.aliases) if (has(alias) && !isNull(alias)) return get(alias)
    return null
}

/** Copie avec le champ écrit (alias retirés). `null` retire le champ. */
fun JSONObject.withField(field: StepField, value: Any?): JSONObject {
    val next = JSONObject(toString())
    field.aliases.forEach { next.remove(it) }
    if (value == null) next.remove(field.key) else next.put(field.key, value)
    return next
}
