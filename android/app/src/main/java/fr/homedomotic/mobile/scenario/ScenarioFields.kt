package fr.homedomotic.mobile.scenario

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.ConfigDocument
import fr.homedomotic.mobile.Device
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.device.parseCapabilities
import fr.homedomotic.mobile.device.stateJson
import fr.homedomotic.mobile.ui.theme.Soft
import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID
import kotlin.math.roundToInt

/** Ce dont les éditeurs ont besoin pour proposer des choix lisibles (appareils par pièce, téléphones…). */
class ScenarioEnv(
    val catalog: ScenarioCatalog,
    val devices: List<Device>,
    val rooms: List<Pair<String, String>>,
    val networks: List<Pair<String, String>>,
    /** deviceId → (rôle, pièce) depuis les affectations. */
    val placement: Map<String, Pair<String?, String?>>,
    val sessionIds: List<String>,
) {
    val names = Names(
        device = { id -> devices.firstOrNull { it.id == id }?.name },
        room = { id -> rooms.firstOrNull { it.first == id }?.second },
        network = { id -> networks.firstOrNull { it.first == id }?.second },
    )

    companion object {
        fun of(state: MobileState, catalog: ScenarioCatalog): ScenarioEnv {
            fun live(kind: String) = state.config.filter { it.kind == kind && !it.deleted }
            fun named(list: List<ConfigDocument>) = list.map { it.id to it.data.optString("name").ifBlank { it.id.take(8) } }
                .sortedBy { it.second.lowercase() }
            val placement = live("assignment").associate { a ->
                a.data.optString("deviceId") to (a.data.optString("role").ifBlank { null } to a.data.optString("roomId").ifBlank { null })
            }
            val sessions = linkedSetOf<String>()
            fun collect(v: Any?) {
                when (v) {
                    is JSONObject -> v.keys().forEach { k ->
                        val x = v.opt(k)
                        if (k == "sessionId" && x is String && x.isNotBlank()) sessions += x else collect(x)
                    }
                    is JSONArray -> (0 until v.length()).forEach { collect(v.opt(it)) }
                }
            }
            live("automation").forEach { collect(it.data) }
            return ScenarioEnv(catalog, state.devices.sortedBy { it.name.lowercase() }, named(live("room")),
                named(live("network_device")), placement, sessions.toList())
        }
    }
}

// ── Petits composants ─────────────────────────────────────────────────────

data class Choice(val value: String, val label: String, val header: String? = null)

/** Menu déroulant pleine largeur, avec en-têtes de groupe optionnels. */
@Composable
fun ChoiceField(label: String, choices: List<Choice>, selected: String?, modifier: Modifier = Modifier.fillMaxWidth(), onPick: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    val current = choices.firstOrNull { it.value == selected }?.label ?: selected?.ifBlank { null } ?: "Choisir…"
    Column(modifier) {
        if (label.isNotEmpty()) Text(label, color = Soft, fontSize = 12.sp)
        Box {
            OutlinedButton(onClick = { open = true }, modifier = Modifier.fillMaxWidth()) {
                Text(current, modifier = Modifier.weight(1f), maxLines = 2)
                Text("▾", color = Soft)
            }
            DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
                var lastHeader: String? = null
                choices.forEach { c ->
                    if (c.header != null && c.header != lastHeader) {
                        lastHeader = c.header
                        Text(c.header, color = Soft, fontSize = 12.sp, fontWeight = FontWeight.SemiBold,
                            modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp))
                    }
                    DropdownMenuItem(text = { Text(c.label) }, onClick = { onPick(c.value); open = false })
                }
            }
        }
    }
}

@Composable
private fun NumberField(label: String, value: Number?, unit: String?, onChange: (Number?) -> Unit) {
    var text by remember(value) { mutableStateOf(value?.let { ScenarioSentence.valueLabel(it) } ?: "") }
    OutlinedTextField(
        value = text,
        onValueChange = { t ->
            text = t
            val parsed = t.replace(',', '.').trim()
            onChange(parsed.toIntOrNull() ?: parsed.toDoubleOrNull())
        },
        label = { Text(label) },
        suffix = unit?.let { { Text(it) } },
        singleLine = true,
        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
        modifier = Modifier.fillMaxWidth(),
    )
}

/** Texte saisi → booléen, nombre ou chaîne. */
fun scalar(text: String): Any = when {
    text == "true" -> true
    text == "false" -> false
    text.trim().toIntOrNull() != null -> text.trim().toInt()
    text.trim().replace(',', '.').toDoubleOrNull() != null && text.isNotBlank() -> text.trim().replace(',', '.').toDouble()
    else -> text
}

// ── Propriétés d’un appareil ──────────────────────────────────────────────

data class PropOption(val property: String, val label: String, val unit: String?, val values: List<String>,
                      val numeric: Boolean, val binary: Boolean, val min: Double?, val max: Double?)

private val HIDDEN = setOf("linkquality", "last_seen", "update", "update_available", "elapsed")

fun propertyOptions(env: ScenarioEnv, deviceId: String, writable: Boolean): List<PropOption> {
    val device = env.devices.firstOrNull { it.id == deviceId } ?: return emptyList()
    val out = linkedMapOf<String, PropOption>()
    parseCapabilities(device.capabilities).forEach { c ->
        if (writable && !c.canWrite) return@forEach
        if (c.property in HIDDEN || out.containsKey(c.property)) return@forEach
        out[c.property] = PropOption(c.property, ScenarioSentence.propertyLabel(c.property).replaceFirstChar { it.uppercase() },
            c.unit ?: ScenarioSentence.PROPERTY_UNITS[c.property], c.values,
            c.type == "numeric", c.type == "binary", c.minimum, c.maximum)
    }
    if (out.isEmpty() && !writable) {
        val state = device.stateJson()
        state.keys().forEach { k ->
            val v = state.opt(k)
            if (k !in HIDDEN && (v is String || v is Number || v is Boolean))
                out[k] = PropOption(k, ScenarioSentence.propertyLabel(k).replaceFirstChar { it.uppercase() },
                    ScenarioSentence.PROPERTY_UNITS[k], emptyList(), v is Number, v is Boolean, null, null)
        }
    }
    return out.values.toList()
}

@Composable
private fun ValueInput(option: PropOption?, property: String, value: Any?, onChange: (Any) -> Unit) {
    when {
        option?.binary == true && option.values.all { it in setOf("ON", "OFF", "true", "false") } || value is Boolean || value == "ON" || value == "OFF" -> {
            val pairs: List<Any> = if (property == "state" || value == "ON" || value == "OFF") listOf("ON", "OFF") else listOf(true, false)
            ChoiceField("Valeur", pairs.map { Choice(it.toString(), ScenarioSentence.binaryPhrase(property, it) ?: ScenarioSentence.valueLabel(it)) },
                (value ?: pairs[0]).toString()) { picked -> onChange(pairs.first { it.toString() == picked }) }
        }
        option != null && option.values.isNotEmpty() ->
            ChoiceField("Valeur", option.values.map { Choice(it, ScenarioSentence.binaryPhrase(property, it) ?: it) }, value?.toString()) { onChange(it) }
        option?.numeric == true || value is Number ->
            NumberField("Valeur", value as? Number, option?.unit) { it?.let(onChange) }
        else -> {
            var text by remember(value) { mutableStateOf(value?.toString() ?: "") }
            OutlinedTextField(text, { text = it; onChange(scalar(it)) }, label = { Text("Valeur") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        }
    }
}

private fun operatorChoices(catalog: ScenarioCatalog, numeric: Boolean): List<Choice> =
    catalog.operators.filterKeys { numeric || it == "eq" }.map { (k, v) -> Choice(k, v.first) }

@Composable
private fun CompareEditor(env: ScenarioEnv, step: JSONObject, onChange: (JSONObject) -> Unit) {
    val props = propertyOptions(env, step.optString("deviceId"), writable = false)
    val property = step.optString("property")
    val option = props.firstOrNull { it.property == property }
    val choices = props.map { Choice(it.property, it.label) }.let { list ->
        if (property.isNotBlank() && list.none { it.value == property }) listOf(Choice(property, ScenarioSentence.propertyLabel(property))) + list else list
    }
    if (choices.isNotEmpty()) {
        ChoiceField("Mesure", choices, property) { p ->
            val o = props.firstOrNull { it.property == p }
            val v: Any = when { o?.binary == true -> if (p == "state") "ON" else true; o?.numeric == true -> 0; o?.values?.isNotEmpty() == true -> o.values[0]; else -> step.opt("value") ?: true }
            onChange(ScenarioModel.copy(step).put("property", p).put("operator", "eq").put("value", v))
        }
    } else {
        var text by remember(property) { mutableStateOf(property) }
        OutlinedTextField(text, { text = it; onChange(ScenarioModel.copy(step).put("property", it.trim())) },
            label = { Text("Propriété (avancé)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
    }
    val numeric = option?.numeric == true || step.opt("value") is Number
    ChoiceField("Comparaison", operatorChoices(env.catalog, numeric), step.optString("operator", "eq")) {
        onChange(ScenarioModel.copy(step).put("operator", it))
    }
    ValueInput(option, property, step.opt("value")) { onChange(ScenarioModel.copy(step).put("value", it)) }
}

@Composable
private fun WeatherEditor(env: ScenarioEnv, field: StepField, step: JSONObject, onChange: (JSONObject) -> Unit) {
    val props = field.properties.orEmpty()
    ChoiceField("Mesure météo", props.map { Choice(it.value, it.label) }, step.optString("property")) {
        onChange(ScenarioModel.copy(step).put("property", it))
    }
    ChoiceField("Comparaison", operatorChoices(env.catalog, true), step.optString("operator", "lt")) {
        onChange(ScenarioModel.copy(step).put("operator", it))
    }
    NumberField("Valeur", step.opt("value") as? Number, props.firstOrNull { it.value == step.optString("property") }?.unit) {
        it?.let { v -> onChange(ScenarioModel.copy(step).put("value", v)) }
    }
}

@Composable
private fun CommandEditor(env: ScenarioEnv, step: JSONObject, onChange: (JSONObject) -> Unit) {
    val props = propertyOptions(env, step.optString("deviceId"), writable = true)
    val property = step.optString("property", "state")
    val choices = (props.map { Choice(it.property, it.label) }).let { list ->
        if (list.none { it.value == property }) listOf(Choice(property, ScenarioSentence.propertyLabel(property))) + list else list
    }
    ChoiceField("Commande", choices, property) { p ->
        val v: Any = when (p) {
            "state" -> "ON"; "brightness" -> 254; "position" -> 100; "color" -> JSONObject().put("hex", "#ffffff")
            else -> props.firstOrNull { it.property == p }?.let { o -> o.values.firstOrNull() ?: if (o.numeric) (o.min ?: 0.0).toInt() else true } ?: true
        }
        onChange(ScenarioModel.copy(step).put("property", p).put("value", v))
    }
    val value = step.opt("value")
    when (property) {
        "state" -> {
            val cover = env.placement[step.optString("deviceId")]?.first == "shutter" || value in setOf("OPEN", "CLOSE", "STOP")
            val options = if (cover) listOf("OPEN" to "Ouvrir", "CLOSE" to "Fermer", "STOP" to "Arrêter")
            else listOf("ON" to "Allumer", "OFF" to "Éteindre", "TOGGLE" to "Inverser")
            ChoiceField("Action", options.map { Choice(it.first, it.second) }, value?.toString()) {
                onChange(ScenarioModel.copy(step).put("value", it))
            }
        }
        "brightness" -> LevelSlider("Luminosité", (value as? Number)?.toInt() ?: 254, 1) {
            onChange(ScenarioModel.copy(step).put("value", it))
        }
        "color" -> {
            var hex by remember(value) { mutableStateOf((value as? JSONObject)?.optString("hex") ?: "#ffffff") }
            OutlinedTextField(hex, { t ->
                hex = t
                if (Regex("#[0-9a-fA-F]{6}").matches(t)) onChange(ScenarioModel.copy(step).put("value", JSONObject().put("hex", t)))
            }, label = { Text("Couleur #RRGGBB") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        }
        else -> ValueInput(props.firstOrNull { it.property == property }, property, value) {
            onChange(ScenarioModel.copy(step).put("value", it))
        }
    }
}

@Composable
private fun LevelSlider(label: String, raw: Int, minRaw: Int, onChange: (Int) -> Unit) {
    var pct by remember(raw) { mutableFloatStateOf((raw / 254f * 100f).coerceIn(0f, 100f)) }
    Column {
        Text("$label : ${pct.roundToInt()} %", color = Soft, fontSize = 12.sp)
        Slider(value = pct, onValueChange = { pct = it }, valueRange = 0f..100f,
            onValueChangeFinished = { onChange((pct / 100f * 254f).roundToInt().coerceIn(minRaw, 254)) })
    }
}

@Composable
private fun AwaitEditor(env: ScenarioEnv, field: StepField, step: JSONObject, onChange: (JSONObject) -> Unit) {
    val list = ScenarioModel.awaitTriggers(step)
    val kinds = field.kinds ?: env.catalog.defs(Section.TRIGGERS).keys.toList()
    Text(field.label.ifBlank { "Événement attendu" }, color = Soft, fontSize = 12.sp)
    list.forEachIndexed { i, t ->
        Surface(shape = MaterialTheme.shapes.medium, color = Color(0xFF243040), modifier = Modifier.fillMaxWidth()) {
            Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(if (i == 0) "Attendre" else "ou", color = Soft, fontSize = 12.sp, modifier = Modifier.weight(1f))
                    if (list.size > 1) TextButton(onClick = {
                        onChange(ScenarioModel.withAwaitTriggers(step, list.filterIndexed { j, _ -> j != i }))
                    }) { Text("Retirer") }
                }
                KindPicker(env.catalog, Section.TRIGGERS, t.optString("kind"), kinds) { kind ->
                    val fresh = env.catalog.newStep(Section.TRIGGERS, kind, deviceId = t.optString("deviceId").ifBlank { null })
                    onChange(ScenarioModel.withAwaitTriggers(step, list.mapIndexed { j, x -> if (j == i) fresh else x }))
                }
                StepFieldsEditor(env, Section.TRIGGERS, t) { changed ->
                    onChange(ScenarioModel.withAwaitTriggers(step, list.mapIndexed { j, x -> if (j == i) changed else x }))
                }
            }
        }
    }
    if (list.size < 8) TextButton(onClick = {
        onChange(ScenarioModel.withAwaitTriggers(step, list + env.catalog.newStep(Section.TRIGGERS, kinds.first())))
    }) { Text(if (list.isEmpty()) "+ Choisir un événement" else "+ ou un autre événement") }
}

/** Sélecteur de type d’étape groupé par famille. */
@Composable
fun KindPicker(catalog: ScenarioCatalog, section: Section, selected: String, only: List<String>? = null, onPick: (String) -> Unit) {
    val choices = catalog.grouped(section, only).flatMap { (group, defs) ->
        defs.map { Choice(it.kind, "${ScenarioCatalog.icon(it)} ${it.label}" + if (it.deprecated) " (obsolète)" else "", group) }
    }
    ChoiceField("Type", choices, selected, onPick = onPick)
}

// ── Éditeur des champs d’une étape ────────────────────────────────────────

@Composable
fun StepFieldsEditor(env: ScenarioEnv, section: Section, step: JSONObject, onChange: (JSONObject) -> Unit) {
    val def = env.catalog.def(section, step.optString("kind")) ?: return
    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
        def.fields.forEach { field -> FieldEditor(env, section, field, step, onChange) }
    }
}

@Composable
private fun FieldEditor(env: ScenarioEnv, section: Section, field: StepField, step: JSONObject, onChange: (JSONObject) -> Unit) {
    val value = step.readField(field)
    fun set(v: Any?) = onChange(step.withField(field, v))
    when (field.type) {
        "device" -> DeviceField(env, field, value as? String ?: "") { id ->
            var next = step.withField(field, id)
            // Une mesure absente du nouvel appareil : on propose la première disponible.
            if (field.key == "deviceId" && next.has("property") && section != Section.ACTIONS) {
                val props = propertyOptions(env, id, writable = false)
                if (props.isNotEmpty() && props.none { it.property == next.optString("property") }) {
                    val p = props.first()
                    next = next.put("property", p.property).put("operator", "eq")
                        .put("value", if (p.binary) (if (p.property == "state") "ON" else true) else if (p.numeric) 0 else p.values.firstOrNull() ?: true)
                }
            }
            onChange(next)
        }
        "room" -> ChoiceField(field.label, env.rooms.map { Choice(it.first, it.second) }, value as? String) { set(it) }
        "network" -> ChoiceField(field.label, env.networks.map { Choice(it.first, it.second) }, value as? String) { set(it) }
        "session" -> {
            val current = value as? String ?: ""
            val ids = if (current.isNotBlank() && current !in env.sessionIds) listOf(current) + env.sessionIds else env.sessionIds
            Row(verticalAlignment = Alignment.Bottom, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                ChoiceField(field.label, ids.map { Choice(it, "« ${it.take(8)} »") }, current, Modifier.weight(1f)) { set(it) }
                TextButton(onClick = { set(UUID.randomUUID().toString()) }) { Text("Nouvelle") }
            }
        }
        "compare" -> CompareEditor(env, step, onChange)
        "weatherCompare" -> WeatherEditor(env, field, step, onChange)
        "command" -> CommandEditor(env, step, onChange)
        "awaitEvents" -> AwaitEditor(env, field, step, onChange)
        "number" -> NumberField(field.label, value as? Number, field.unit) { set(it) }
        "offset" -> NumberField(field.label.ifBlank { "Décalage" }, value as? Number ?: 0, "min") { set(it ?: 0) }
        "level" -> LevelSlider(field.label, (value as? Number)?.toInt() ?: 254, (field.min ?: 0.0).toInt()) { set(it) }
        "time" -> {
            var text by remember(value) { mutableStateOf(value as? String ?: "") }
            OutlinedTextField(text, { text = it; set(it.trim()) }, label = { Text("${field.label} (HH:mm)") }, singleLine = true,
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), modifier = Modifier.fillMaxWidth())
        }
        "text" -> {
            var text by remember(value) { mutableStateOf(value as? String ?: "") }
            OutlinedTextField(text, { text = it; set(it) }, label = { Text(field.label) }, modifier = Modifier.fillMaxWidth())
        }
        "bool" -> Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(field.label)
                Text(if (value == true) field.trueText ?: "oui" else field.falseText ?: "non", color = Soft, fontSize = 12.sp)
            }
            Switch(checked = value == true, onCheckedChange = { set(it) })
        }
        "enum" -> ChoiceField(field.label, env.catalog.enumOptions(field).map { Choice(it.value, it.label) }, value?.toString()) { set(it) }
        else -> Text("Champ « ${field.key} » : modifiable en JSON.", color = Soft, fontSize = 12.sp)
    }
}

@Composable
private fun DeviceField(env: ScenarioEnv, field: StepField, value: String, onPick: (String) -> Unit) {
    var showAll by remember { mutableStateOf(false) }
    fun matches(d: Device): Boolean {
        if (field.filterRole == null && field.filterCapability == null) return true
        if (field.filterRole != null && env.placement[d.id]?.first == field.filterRole) return true
        val cap = field.filterCapability ?: return false
        return parseCapabilities(d.capabilities).any { it.property == cap } || d.stateJson().has(cap)
    }
    val filtered = env.devices.filter { showAll || matches(it) }.ifEmpty { env.devices }
    val roomName = env.rooms.toMap()
    val choices = buildList {
        if (field.allowEvent) add(Choice(ScenarioSentence.EVENT_DEVICE, "L’appareil qui a déclenché le scénario", "Spécial"))
        filtered.map { d -> d to (env.placement[d.id]?.second?.let(roomName::get) ?: "Sans pièce") }
            .sortedWith(compareBy({ it.second }, { it.first.name.lowercase() }))
            .forEach { (d, room) -> add(Choice(d.id, d.name, room)) }
        if (value.isNotBlank() && none { it.value == value }) add(0, Choice(value, env.names.device(value) ?: value))
    }
    ChoiceField(field.label.ifBlank { "Appareil" }, choices, value) { onPick(it) }
    if (field.filterRole != null || field.filterCapability != null) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Checkbox(checked = showAll, onCheckedChange = { showAll = it })
            Text("Afficher tous les appareils", color = Soft, fontSize = 13.sp)
        }
    }
}
