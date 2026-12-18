package fr.homedomotic.mobile.scenario

import org.json.JSONArray
import org.json.JSONObject

/**
 * Édition sans perte : on manipule l’arbre JSON du scénario, les clés inconnues sont conservées.
 * Miroir de `web/src/scenarios/model.ts`.
 */
object ScenarioModel {
    fun copy(o: JSONObject) = JSONObject(o.toString())

    fun triggers(s: JSONObject): List<JSONObject> {
        val many = s.optJSONArray("triggers")
        if (many != null && many.length() > 0) return (0 until many.length()).mapNotNull { many.optJSONObject(it) }
        return listOfNotNull(s.optJSONObject("trigger"))
    }

    /** Conditions racine en objet ; accepte l’ancien format (tableau) et l’absence. */
    fun conditions(s: JSONObject): JSONObject = when (val c = s.opt("conditions")) {
        is JSONArray -> JSONObject().put("all", c)
        is JSONObject -> c
        else -> JSONObject().put("all", JSONArray())
    }

    fun actions(s: JSONObject): List<JSONObject> {
        val a = s.optJSONArray("actions") ?: return emptyList()
        return (0 until a.length()).mapNotNull { a.optJSONObject(it) }
    }

    fun withTriggers(s: JSONObject, list: List<JSONObject>): JSONObject = copy(s).apply {
        put("triggers", JSONArray(list))
        if (list.isNotEmpty()) put("trigger", list[0]) else remove("trigger")
    }

    fun withConditions(s: JSONObject, c: JSONObject): JSONObject = copy(s).put("conditions", c)
    fun withActions(s: JSONObject, list: List<JSONObject>): JSONObject = copy(s).put("actions", JSONArray(list))

    /** Forme attendue par le serveur : `schemaVersion`, `triggers[]` + `trigger`, `conditions` objet. */
    fun normalize(s: JSONObject): JSONObject {
        val out = copy(s)
        out.put("schemaVersion", 1)
        out.put("name", out.optString("name").trim())
        out.put("enabled", out.optBoolean("enabled", true))
        val t = triggers(out)
        out.put("triggers", JSONArray(t))
        if (t.isNotEmpty()) out.put("trigger", t[0])
        out.put("conditions", conditions(out))
        out.put("actions", JSONArray(actions(out)))
        return out
    }

    fun empty(): JSONObject = JSONObject()
        .put("schemaVersion", 1).put("name", "").put("enabled", true)
        .put("triggers", JSONArray().put(JSONObject().put("kind", "manual.only")))
        .put("trigger", JSONObject().put("kind", "manual.only"))
        .put("conditions", JSONObject().put("all", JSONArray()))
        .put("actions", JSONArray())

    fun isManual(s: JSONObject) = triggers(s).any { it.optString("kind") == "manual.only" }
    fun isArchived(s: JSONObject) = s.optString("name").startsWith("[archivé]")

    // ── Conditions ─────────────────────────────────────────────────────────

    /** "all" | "any" | "not" | "leaf" */
    fun groupKind(c: JSONObject): String = when {
        c.optJSONArray("all") != null -> "all"
        c.optJSONArray("any") != null -> "any"
        c.optJSONObject("not") != null -> "not"
        else -> "leaf"
    }

    fun children(c: JSONObject): List<JSONObject> {
        val k = groupKind(c)
        if (k != "all" && k != "any") return emptyList()
        val a = c.getJSONArray(k)
        return (0 until a.length()).mapNotNull { a.optJSONObject(it) }
    }

    /** Résout un chemin d’historique (`["all",1,"not"]`). */
    fun conditionAt(root: JSONObject, path: List<Any>): JSONObject? {
        var node: Any? = root
        for (segment in path) {
            node = when {
                segment is Number && node is JSONArray -> node.opt(segment.toInt())
                segment is String && node is JSONObject -> node.opt(segment)
                else -> null
            }
        }
        return node as? JSONObject
    }

    // ── wait.event ─────────────────────────────────────────────────────────

    private val awaitFields = listOf("deviceId", "property", "operator", "value", "networkDeviceId")

    fun awaitTriggers(action: JSONObject): List<JSONObject> {
        val any = action.optJSONArray("awaitAny")
        if (any != null && any.length() > 0) return (0 until any.length()).mapNotNull { any.optJSONObject(it) }
        val kind = action.optString("awaitKind")
        if (kind.isBlank()) return emptyList()
        val t = JSONObject().put("kind", kind)
        awaitFields.forEach { if (action.has(it)) t.put(it, action.get(it)) }
        return listOf(t)
    }

    fun withAwaitTriggers(action: JSONObject, list: List<JSONObject>): JSONObject {
        val next = copy(action)
        next.remove("awaitAny"); next.remove("awaitKind")
        awaitFields.forEach { next.remove(it) }
        if (list.size == 1) {
            val t = list[0]
            next.put("awaitKind", t.optString("kind"))
            awaitFields.forEach { if (t.has(it)) next.put(it, t.get(it)) }
        } else if (list.size > 1) next.put("awaitAny", JSONArray(list))
        return next
    }

    /** Clé de la condition « seulement si » d’une action (`when`, ou l’alias `if`). */
    fun whenKey(action: JSONObject) = if (!action.has("when") && action.has("if")) "if" else "when"

    // ── Validation (bornes du catalogue = bornes de ConfigValidator) ───────

    private val clock = Regex("^([01]\\d|2[0-3]):[0-5]\\d$")

    private fun missing(v: Any?) = v == null || v == JSONObject.NULL || (v is String && v.isEmpty())

    fun validateStep(catalog: ScenarioCatalog, section: Section, step: JSONObject): List<String> {
        val def = catalog.def(section, step.optString("kind")) ?: return emptyList()
        val errors = mutableListOf<String>()
        for (field in def.fields) {
            val value = step.readField(field)
            when (field.type) {
                "device", "room", "network", "session", "enum" ->
                    if (field.required && missing(value)) errors += "${field.label} à choisir"
                    else if (field.type == "enum" && !missing(value) && field.optionsRef != "triggerKinds" &&
                        catalog.enumOptions(field).none { it.value == value.toString() }) errors += "${field.label} : valeur inconnue"
                "compare", "weatherCompare", "command" -> {
                    if (step.optString("property").isBlank()) errors += if (field.type == "command") "Commande à choisir" else "Propriété à choisir"
                    val v = step.opt("value")
                    if (missing(v)) errors += "Valeur à saisir"
                    else if (field.type != "command" && step.optString("operator", "eq") != "eq" && v !is Number) errors += "La comparaison demande un nombre"
                }
                "awaitEvents" -> {
                    val list = awaitTriggers(step)
                    if (list.isEmpty()) errors += "Événement attendu à choisir"
                    if (list.size > 8) errors += "8 événements attendus au maximum"
                    list.forEach { t -> validateStep(catalog, Section.TRIGGERS, t).forEach { errors += "Événement attendu : $it" } }
                }
                "number", "level", "offset" -> when {
                    missing(value) -> if (field.required) errors += "${field.label} à saisir"
                    value !is Number -> errors += "${field.label} : nombre attendu"
                    (field.min != null && value.toDouble() < field.min) || (field.max != null && value.toDouble() > field.max) ->
                        errors += "${field.label} entre ${field.min?.toInt()} et ${field.max?.toInt()}${field.unit?.let { " $it" } ?: ""}"
                }
                "time" -> if (value !is String || !clock.matches(value)) errors += "${field.label} : heure HH:mm"
                "text" -> if (field.required && (value !is String || value.isBlank())) errors += "${field.label} à saisir"
                    else if (field.max != null && value is String && value.length > field.max) errors += "${field.label} : ${field.max.toInt()} caractères max"
            }
        }
        return errors
    }

    data class Problem(val where: String, val message: String) {
        override fun toString() = "$where : $message"
    }

    private fun validateTree(catalog: ScenarioCatalog, c: JSONObject, where: String, depth: Int, out: MutableList<Problem>) {
        if (depth > 5) { out += Problem(where, "Conditions trop imbriquées (5 niveaux max)"); return }
        when (groupKind(c)) {
            "all", "any" -> {
                val list = children(c)
                if (list.size > 20) out += Problem(where, "20 conditions max par groupe")
                list.forEachIndexed { i, child -> validateTree(catalog, child, "$where › ${i + 1}", depth + 1, out) }
            }
            "not" -> validateTree(catalog, c.getJSONObject("not"), where, depth + 1, out)
            else -> {
                if (catalog.def(Section.CONDITIONS, c.optString("kind")) == null && c.optString("kind").isBlank())
                    out += Problem(where, "Condition vide")
                validateStep(catalog, Section.CONDITIONS, c).forEach { out += Problem(where, it) }
            }
        }
    }

    fun validate(catalog: ScenarioCatalog, s: JSONObject): List<Problem> {
        val out = mutableListOf<Problem>()
        val name = s.optString("name").trim()
        if (name.isEmpty()) out += Problem("Nom", "Nom requis") else if (name.length > 100) out += Problem("Nom", "100 caractères max")
        val t = triggers(s)
        if (t.isEmpty()) out += Problem("Quand", "Au moins un déclencheur")
        if (t.size > 10) out += Problem("Quand", "10 déclencheurs max")
        t.forEachIndexed { i, step -> validateStep(catalog, Section.TRIGGERS, step).forEach { out += Problem("Quand ${i + 1}", it) } }
        validateTree(catalog, conditions(s), "Si", 0, out)
        val a = actions(s)
        if (a.isEmpty()) out += Problem("Alors", "Au moins une action")
        if (a.size > 20) out += Problem("Alors", "20 actions max")
        a.forEachIndexed { i, step ->
            validateStep(catalog, Section.ACTIONS, step).forEach { out += Problem("Action ${i + 1}", it) }
            step.optJSONObject(whenKey(step))?.let { validateTree(catalog, it, "Action ${i + 1} › seulement si", 0, out) }
        }
        if (a.any { it.optString("kind") == "room.regulate_lux" }) {
            val sensor = a.firstOrNull()?.optString("sensorId")
            val ok = a.size == 1 && t.any { it.optString("kind") == "sensor.lux" && it.optString("deviceId") == sensor }
            if (!ok) out += Problem("Alors", "La régulation doit être la seule action, déclenchée par une mesure du même capteur")
        }
        return out
    }
}
