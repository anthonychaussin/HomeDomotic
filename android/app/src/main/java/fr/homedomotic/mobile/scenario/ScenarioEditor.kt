package fr.homedomotic.mobile.scenario

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Ink
import fr.homedomotic.mobile.ui.theme.Soft
import org.json.JSONArray
import org.json.JSONObject
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter

internal val Surface1 = Color(0xFF293544)
internal val Surface0 = Color(0xFF1D2632)
private val Blocked = Color(0xFFFF9FB0)
private val Waiting = Color(0xFFFFD39A)
private val Ok = Color(0xFF8FE3A8)

// ── Feuille d’édition d’une étape ─────────────────────────────────────────

/**
 * Bottom sheet d’une étape. `onDone(null)` = supprimer. Le type peut changer (les gardes « seulement si » restent).
 * Un type inconnu du catalogue s’édite en JSON brut, pour cette étape seulement.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun StepSheet(
    env: ScenarioEnv,
    section: Section,
    initial: JSONObject,
    isNew: Boolean,
    onDismiss: () -> Unit,
    onDone: (JSONObject?) -> Unit,
) {
    var step by remember { mutableStateOf(ScenarioModel.copy(initial)) }
    var confirmDiscard by remember { mutableStateOf(false) }
    val dirty = step.toString() != initial.toString()
    // L’état de la feuille garde la première lambda : on lit `dirty` à jour via une référence.
    val dirtyNow by rememberUpdatedState(dirty)
    val sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true, confirmValueChange = { v ->
        if (v == SheetValue.Hidden && dirtyNow) { confirmDiscard = true; false } else true
    })
    val def = env.catalog.def(section, step.optString("kind"))
    val errors = if (def != null) ScenarioModel.validateStep(env.catalog, section, step) else emptyList()
    ModalBottomSheet(onDismissRequest = { if (dirty) confirmDiscard = true else onDismiss() }, sheetState = sheetState, containerColor = Ink) {
        Column(
            Modifier.padding(horizontal = 18.dp).padding(bottom = 28.dp).verticalScroll(rememberScrollState()),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(
                when (section) { Section.TRIGGERS -> "Déclencheur"; Section.CONDITIONS -> "Condition"; Section.ACTIONS -> "Action" },
                color = Soft, fontSize = 12.sp,
            )
            Text(ScenarioSentence.step(env.catalog, section, step, env.names), fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
            KindPicker(env.catalog, section, step.optString("kind")) { kind ->
                if (kind == step.optString("kind")) return@KindPicker
                val fresh = env.catalog.newStep(section, kind, deviceId = step.optString("deviceId").ifBlank { null },
                    roomId = step.optString("roomId").ifBlank { null }, networkDeviceId = step.optString("networkDeviceId").ifBlank { null })
                if (section == Section.ACTIONS) listOf("when", "if").forEach { k -> step.optJSONObject(k)?.let { fresh.put(k, it) } }
                step = fresh
            }
            def?.note?.let { Text(it, color = Soft, fontSize = 13.sp) }
            if (def?.deprecated == true) Text("⚠ Étape obsolète : le moteur l’ignore aujourd’hui.", color = Waiting, fontSize = 13.sp)
            if (def != null) {
                StepFieldsEditor(env, section, step) { step = it }
            } else {
                Text("Étape avancée « ${step.optString("kind")} » : inconnue de cette version, modifiable en JSON.", color = Waiting, fontSize = 13.sp)
            }
            if (section == Section.ACTIONS) GuardEditor(env, step) { step = it }
            JsonBlock(step, startOpen = def == null) { step = it }
            errors.forEach { Text("• $it", color = Blocked, fontSize = 13.sp) }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                if (!isNew) TextButton(onClick = { onDone(null) }) { Text("Supprimer", color = Danger) }
                Spacer(Modifier.weight(1f))
                TextButton(onClick = { if (dirty) confirmDiscard = true else onDismiss() }) { Text("Annuler") }
                Button(onClick = { onDone(step) }, enabled = errors.isEmpty()) { Text(if (isNew) "Ajouter" else "Valider") }
            }
        }
    }
    if (confirmDiscard) AlertDialog(
        onDismissRequest = { confirmDiscard = false },
        title = { Text("Abandonner les modifications de cette étape ?") },
        confirmButton = { TextButton(onClick = { confirmDiscard = false; onDismiss() }) { Text("Abandonner") } },
        dismissButton = { TextButton(onClick = { confirmDiscard = false }) { Text("Continuer") } },
    )
}

/** « Seulement si… » d’une action : une condition (arbre) évaluée juste avant elle. */
@Composable
private fun GuardEditor(env: ScenarioEnv, step: JSONObject, onChange: (JSONObject) -> Unit) {
    val key = ScenarioModel.whenKey(step)
    val guard = step.optJSONObject(key)
    HorizontalDivider(color = Surface1)
    Text("Seulement si…", fontWeight = FontWeight.SemiBold)
    if (guard == null) {
        Text("L’action s’exécute toujours. Ajoutez une condition pour la sauter dans certains cas.", color = Soft, fontSize = 13.sp)
        TextButton(onClick = {
            onChange(ScenarioModel.copy(step).put("when", JSONObject().put("all", JSONArray())))
        }) { Text("+ Ajouter une condition à cette action") }
    } else {
        ConditionTree(env, guard, onChange = { c ->
            val next = ScenarioModel.copy(step)
            if (ScenarioModel.children(c).isEmpty() && ScenarioModel.groupKind(c) in setOf("all", "any")) next.remove(key) else next.put(key, c)
            onChange(next)
        })
        TextButton(onClick = { onChange(ScenarioModel.copy(step).apply { remove(key) }) }) { Text("Retirer la condition", color = Danger) }
    }
}

@Composable
private fun JsonBlock(step: JSONObject, startOpen: Boolean, onChange: (JSONObject) -> Unit) {
    var open by remember { mutableStateOf(startOpen) }
    var text by remember(step.toString()) { mutableStateOf(step.toString(2)) }
    var error by remember { mutableStateOf<String?>(null) }
    TextButton(onClick = { open = !open }) { Text(if (open) "▾ JSON de cette étape" else "▸ JSON de cette étape", color = Soft) }
    if (open) {
        OutlinedTextField(text, { text = it; error = null }, textStyle = LocalTextStyle.current.copy(fontFamily = FontFamily.Monospace, fontSize = 12.sp),
            modifier = Modifier.fillMaxWidth())
        error?.let { Text(it, color = Blocked, fontSize = 12.sp) }
        TextButton(onClick = {
            runCatching { JSONObject(text) }.onSuccess { if (it.optString("kind").isBlank()) error = "Le champ « kind » est requis." else onChange(it) }
                .onFailure { error = "JSON invalide : ${it.message?.take(80)}" }
        }) { Text("Appliquer le JSON") }
    }
}

// ── Arbre de conditions ───────────────────────────────────────────────────

/**
 * Éditeur d’un arbre all/any/not. Une feuille ou un `not` à la racine est affiché enveloppé dans « toutes ».
 * `highlight` : chemin de la condition qui a bloqué (historique ou test).
 */
@Composable
fun ConditionTree(env: ScenarioEnv, root: JSONObject, highlight: List<Any>? = null, onChange: (JSONObject) -> Unit) {
    val wrapped = ScenarioModel.groupKind(root) !in setOf("all", "any")
    val node = if (wrapped) JSONObject().put("all", JSONArray().put(root)) else root
    val path: List<Any> = emptyList()
    // Chemin surligné vu depuis le nœud affiché (on ajoute ["all",0] si la racine a été enveloppée).
    val shown = if (wrapped && highlight != null) listOf<Any>("all", 0) + highlight else highlight
    ConditionGroup(env, node, path, shown, depth = 0, onChange = onChange, onRemove = null)
}

@Composable
private fun ConditionGroup(env: ScenarioEnv, node: JSONObject, path: List<Any>, highlight: List<Any>?, depth: Int,
                           onChange: (JSONObject) -> Unit, onRemove: (() -> Unit)?) {
    val kind = ScenarioModel.groupKind(node)
    val items = ScenarioModel.children(node)
    var editing by remember { mutableStateOf<Int?>(null) }
    var adding by remember { mutableStateOf(false) }
    fun replace(list: List<JSONObject>) = onChange(JSONObject().put(kind, JSONArray(list)))
    Surface(
        shape = RoundedCornerShape(14.dp),
        color = if (depth == 0) Color.Transparent else Surface0,
        border = if (depth == 0) null else BorderStroke(1.dp, Surface1),
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.padding(if (depth == 0) 0.dp else 8.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                if (items.size > 1 || depth > 0) {
                    ChoiceField("", listOf(Choice("all", "Toutes ces conditions"), Choice("any", "Au moins une de ces conditions")), kind,
                        Modifier.weight(1f)) { k -> if (k != kind) onChange(JSONObject().put(k, JSONArray(items))) }
                } else Spacer(Modifier.weight(1f))
                onRemove?.let { TextButton(onClick = it) { Text("✕", color = Danger) } }
            }
            items.forEachIndexed { i, child ->
                val childPath = path + kind + i
                val childKind = ScenarioModel.groupKind(child)
                val update = { c: JSONObject -> replace(items.mapIndexed { j, x -> if (j == i) c else x }) }
                val remove = { replace(items.filterIndexed { j, _ -> j != i }) }
                if (childKind == "all" || childKind == "any") {
                    ConditionGroup(env, child, childPath, highlight, depth + 1, update, remove)
                } else {
                    val negated = childKind == "not"
                    val leaf = if (negated) child.getJSONObject("not") else child
                    val leafPath = if (negated) childPath + "not" else childPath
                    val isBlocked = highlight != null && (highlight == childPath || highlight == leafPath)
                    ConditionLeafRow(
                        text = ScenarioSentence.condition(env.catalog, leaf, env.names),
                        negated = negated,
                        blocked = isBlocked,
                        onClick = { if (ScenarioModel.groupKind(leaf) == "leaf") editing = i },
                        onToggleNot = { update(if (negated) leaf else JSONObject().put("not", leaf)) },
                        onRemove = remove,
                    )
                    if (editing == i) {
                        StepSheet(env, Section.CONDITIONS, leaf, isNew = false, onDismiss = { editing = null }) { c ->
                            editing = null
                            if (c == null) remove() else update(if (negated) JSONObject().put("not", c) else c)
                        }
                    }
                    if (negated && ScenarioModel.groupKind(leaf) in setOf("all", "any")) {
                        ConditionGroup(env, leaf, leafPath, highlight, depth + 1, { c -> update(JSONObject().put("not", c)) }, remove)
                    }
                }
            }
            if (items.isEmpty()) Text("Aucune condition : le scénario s’exécute toujours.", color = Soft, fontSize = 13.sp)
            Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                if (items.size < 20) TextButton(onClick = { adding = true }) { Text("+ Condition") }
                if (depth < 4 && items.size < 20) TextButton(onClick = {
                    replace(items + JSONObject().put(if (kind == "all") "any" else "all", JSONArray()))
                }) { Text(if (kind == "all") "+ Groupe « ou »" else "+ Groupe « et »") }
            }
        }
    }
    if (adding) {
        val fresh = remember { env.catalog.newStep(Section.CONDITIONS, "mode") }
        StepSheet(env, Section.CONDITIONS, fresh, isNew = true, onDismiss = { adding = false }) { c ->
            adding = false
            if (c != null) replace(items + c)
        }
    }
}

@Composable
private fun ConditionLeafRow(text: String, negated: Boolean, blocked: Boolean, onClick: () -> Unit, onToggleNot: () -> Unit, onRemove: () -> Unit) {
    Surface(
        shape = RoundedCornerShape(12.dp),
        color = Surface1,
        border = if (blocked) BorderStroke(2.dp, Blocked) else null,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.clickable(onClick = onClick).padding(start = 12.dp, end = 4.dp, top = 6.dp, bottom = 6.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                if (negated) Text("PAS ", color = Waiting, fontWeight = FontWeight.Bold, fontSize = 12.sp)
                Text(text, modifier = Modifier.weight(1f))
                TextButton(onClick = onToggleNot, contentPadding = PaddingValues(horizontal = 6.dp)) { Text("¬", color = Soft) }
                TextButton(onClick = onRemove, contentPadding = PaddingValues(horizontal = 6.dp)) { Text("✕", color = Danger) }
            }
            if (blocked) Text("⛔ C’est elle qui a bloqué", color = Blocked, fontSize = 12.sp)
        }
    }
}

// ── Timeline Quand / Si / Alors ───────────────────────────────────────────

private sealed interface Editing {
    data class Trigger(val index: Int?) : Editing
    data class Action(val index: Int?, val insertAt: Int) : Editing
}

@Composable
fun ScenarioTimeline(env: ScenarioEnv, scenario: JSONObject, highlight: List<Any>?, liveMarks: Map<Int, String>, onChange: (JSONObject) -> Unit) {
    val triggers = ScenarioModel.triggers(scenario)
    val actions = ScenarioModel.actions(scenario)
    var editing by remember { mutableStateOf<Editing?>(null) }
    Column(verticalArrangement = Arrangement.spacedBy(14.dp)) {
        Lane("QUAND", if (triggers.size > 1) "l’un de ces événements" else null) {
            triggers.forEachIndexed { i, t ->
                StepRow(ScenarioCatalog.icon(env.catalog.def(Section.TRIGGERS, t.optString("kind"))),
                    ScenarioSentence.step(env.catalog, Section.TRIGGERS, t, env.names), onClick = { editing = Editing.Trigger(i) })
            }
            if (triggers.size < 10) TextButton(onClick = { editing = Editing.Trigger(null) }) { Text("+ Déclencheur") }
        }
        Lane("SI", "conditions vérifiées au déclenchement") {
            ConditionTree(env, ScenarioModel.conditions(scenario), highlight) { onChange(ScenarioModel.withConditions(scenario, it)) }
        }
        Lane("ALORS", null) {
            actions.forEachIndexed { i, a ->
                InsertHere { editing = Editing.Action(null, i) }
                val def = env.catalog.def(Section.ACTIONS, a.optString("kind"))
                val guard = a.optJSONObject(ScenarioModel.whenKey(a))
                ActionRow(
                    number = i + 1,
                    icon = ScenarioCatalog.icon(def),
                    text = ScenarioSentence.step(env.catalog, Section.ACTIONS, a, env.names),
                    guard = guard?.let { "↳ seulement si ${ScenarioSentence.condition(env.catalog, it, env.names, inline = true)}" },
                    live = liveMarks[i],
                    dimmed = def?.deprecated == true,
                    onClick = { editing = Editing.Action(i, i) },
                    onUp = if (i > 0) { { onChange(ScenarioModel.withActions(scenario, actions.toMutableList().apply { add(i - 1, removeAt(i)) })) } } else null,
                    onDown = if (i < actions.size - 1) { { onChange(ScenarioModel.withActions(scenario, actions.toMutableList().apply { add(i + 1, removeAt(i)) })) } } else null,
                    onCopy = if (actions.size < 20) { { onChange(ScenarioModel.withActions(scenario, actions.toMutableList().apply { add(i + 1, ScenarioModel.copy(a)) })) } } else null,
                    onRemove = { onChange(ScenarioModel.withActions(scenario, actions.filterIndexed { j, _ -> j != i })) },
                )
            }
            if (actions.size < 20) TextButton(onClick = { editing = Editing.Action(null, actions.size) }) { Text("+ Action") }
        }
    }
    when (val e = editing) {
        is Editing.Trigger -> {
            val initial = remember(e) { e.index?.let { triggers[it] } ?: env.catalog.newStep(Section.TRIGGERS, "device.changed") }
            StepSheet(env, Section.TRIGGERS, initial, isNew = e.index == null, onDismiss = { editing = null }) { t ->
                editing = null
                val list = triggers.toMutableList()
                when {
                    e.index == null -> if (t != null) list += t
                    t == null -> list.removeAt(e.index)
                    else -> list[e.index] = t
                }
                onChange(ScenarioModel.withTriggers(scenario, list))
            }
        }
        is Editing.Action -> {
            val initial = remember(e) { e.index?.let { actions[it] } ?: env.catalog.newStep(Section.ACTIONS, "device.set") }
            StepSheet(env, Section.ACTIONS, initial, isNew = e.index == null, onDismiss = { editing = null }) { a ->
                editing = null
                val list = actions.toMutableList()
                when {
                    e.index == null -> if (a != null) list.add(e.insertAt.coerceAtMost(list.size), a)
                    a == null -> list.removeAt(e.index)
                    else -> list[e.index] = a
                }
                onChange(ScenarioModel.withActions(scenario, list))
            }
        }
        null -> Unit
    }
}

@Composable
private fun Lane(title: String, subtitle: String?, content: @Composable ColumnScope.() -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Row(verticalAlignment = Alignment.Bottom, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Text(title, color = Gold, fontWeight = FontWeight.Bold, fontSize = 13.sp, letterSpacing = 1.sp)
            subtitle?.let { Text(it, color = Soft, fontSize = 12.sp) }
        }
        content()
    }
}

@Composable
private fun StepRow(icon: String, text: String, onClick: () -> Unit) {
    Surface(shape = RoundedCornerShape(12.dp), color = Surface1, modifier = Modifier.fillMaxWidth()) {
        Row(Modifier.clickable(onClick = onClick).padding(horizontal = 12.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(icon, modifier = Modifier.padding(end = 10.dp))
            Text(text, modifier = Modifier.weight(1f))
            Text("✎", color = Soft)
        }
    }
}

@Composable
private fun InsertHere(onClick: () -> Unit) {
    Text("+ insérer ici", color = Soft.copy(alpha = 0.6f), fontSize = 11.sp,
        modifier = Modifier.fillMaxWidth().clickable(onClick = onClick).padding(start = 36.dp, top = 0.dp, bottom = 0.dp))
}

@Composable
private fun ActionRow(number: Int, icon: String, text: String, guard: String?, live: String?, dimmed: Boolean, onClick: () -> Unit,
                      onUp: (() -> Unit)?, onDown: (() -> Unit)?, onCopy: (() -> Unit)?, onRemove: () -> Unit) {
    Surface(
        shape = RoundedCornerShape(12.dp),
        color = Surface1,
        border = if (live != null) BorderStroke(2.dp, Waiting) else null,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(Modifier.clickable(onClick = onClick).padding(horizontal = 12.dp, vertical = 8.dp)) {
            Row(verticalAlignment = Alignment.Top) {
                Text("$number.", color = Soft, modifier = Modifier.width(26.dp))
                Text(icon, modifier = Modifier.padding(end = 8.dp))
                Column(Modifier.weight(1f)) {
                    Text(text, color = if (dimmed) Soft else Color.Unspecified)
                    guard?.let { Text(it, color = Soft, fontSize = 12.sp) }
                    live?.let { Text(it, color = Waiting, fontSize = 12.sp, fontWeight = FontWeight.SemiBold) }
                }
            }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
                SmallTool("↑", onUp); SmallTool("↓", onDown); SmallTool("⧉", onCopy); SmallTool("✕", onRemove, Danger)
            }
        }
    }
}

@Composable
private fun SmallTool(label: String, onClick: (() -> Unit)?, color: Color = Soft) {
    TextButton(onClick = { onClick?.invoke() }, enabled = onClick != null, contentPadding = PaddingValues(horizontal = 4.dp),
        modifier = Modifier.heightIn(min = 32.dp)) { Text(label, color = if (onClick != null) color else color.copy(alpha = 0.3f)) }
}

// ── Historique « que s’est-il passé ? » ───────────────────────────────────

private data class StatusView(val icon: String, val label: String, val color: Color)

private val STATUS = mapOf(
    "started" to StatusView("▶", "en cours", Color(0xFF9FD3FF)),
    "done" to StatusView("✓", "terminé", Ok),
    "waiting" to StatusView("⏳", "en attente", Waiting),
    "aborted" to StatusView("⛔", "interrompu", Blocked),
    "failed" to StatusView("✖", "échec", Color(0xFFFF6B81)),
    "timed_out" to StatusView("⌛", "délai dépassé", Color(0xFFFFB37A)),
)

fun formatTime(iso: String): String = runCatching {
    val t = Instant.parse(iso).atZone(ZoneId.systemDefault())
    val pattern = if (t.toLocalDate() == LocalDate.now()) "HH:mm" else "dd/MM HH:mm"
    t.format(DateTimeFormatter.ofPattern(pattern))
}.getOrDefault(iso.take(16))

private fun detailsText(raw: String): String = runCatching {
    when (val v = org.json.JSONTokener(raw).nextValue()) {
        is String -> v
        is JSONObject -> if (v.optString("source") == "manual") "Lancé à la main" else ""
        else -> ""
    }
}.getOrDefault(raw)

fun pathOf(array: JSONArray?): List<Any>? = array?.let { a -> (0 until a.length()).map { a.get(it).let { x -> if (x is Number) x.toInt() else x.toString() } } }

/** Actions en cours ou en attente (index → texte), depuis la progression live. */
fun liveMarks(history: JSONObject?): Map<Int, String> {
    val live = history?.optJSONArray("live") ?: return emptyMap()
    val out = mutableMapOf<Int, String>()
    for (i in 0 until live.length()) {
        val steps = live.optJSONObject(i)?.optJSONArray("steps") ?: continue
        for (j in 0 until steps.length()) {
            val s = steps.optJSONObject(j) ?: continue
            when (s.optString("status")) {
                "waiting" -> out[s.optInt("index")] = "⏳ En attente ici" + (s.optString("waitUntil").ifBlank { null }?.let { " (jusqu’à ${formatTime(it)})" } ?: "")
                "running" -> out[s.optInt("index")] = "▶ En cours"
            }
        }
    }
    return out
}

@Composable
fun ScenarioHistoryPanel(env: ScenarioEnv, scenario: JSONObject, history: JSONObject?, error: String?, onShowBlocked: (List<Any>) -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Text("Que s’est-il passé ?", fontWeight = FontWeight.SemiBold)
        if (error != null) { Text(error, color = Soft, fontSize = 13.sp); return@Column }
        if (history == null) { Text("Chargement de l’historique…", color = Soft, fontSize = 13.sp); return@Column }
        data class Row(val at: String, val content: @Composable () -> Unit)
        val rows = mutableListOf<Row>()
        val runs = history.optJSONArray("runs") ?: JSONArray()
        for (i in 0 until runs.length()) {
            val r = runs.getJSONObject(i)
            val s = STATUS[r.optString("status")] ?: StatusView("•", r.optString("status"), Soft)
            val text = detailsText(r.optString("details"))
            rows += Row(r.optString("startedAt")) {
                HistoryLine(s.icon, s.color, formatTime(r.optString("startedAt")), s.label + if (text.isNotBlank()) " — $text" else "")
            }
        }
        val blocked = history.optJSONArray("blocked") ?: JSONArray()
        for (i in 0 until blocked.length()) {
            val b = blocked.getJSONObject(i)
            val path = pathOf(b.optJSONArray("path")) ?: emptyList()
            val node = ScenarioModel.conditionAt(ScenarioModel.conditions(scenario), path)
            val what = node?.let { ScenarioSentence.condition(env.catalog, it, env.names) } ?: "une condition modifiée depuis"
            val repeats = b.optInt("repeats", 1)
            rows += Row(b.optString("lastAt")) {
                Column {
                    HistoryLine("⛔", Blocked, formatTime(b.optString("lastAt")),
                        "bloqué par « $what »" + if (repeats > 1) " · $repeats fois" else "")
                    if (node != null) Text("voir", color = Gold, fontSize = 12.sp,
                        modifier = Modifier.padding(start = 94.dp).clickable { onShowBlocked(path) })
                }
            }
        }
        if (rows.isEmpty()) Text("Rien depuis le dernier démarrage du Pi.", color = Soft, fontSize = 13.sp)
        rows.sortedByDescending { it.at }.take(15).forEach { it.content() }
        Text("Les blocages sont gardés en mémoire (30 derniers) jusqu’au redémarrage du Pi.", color = Soft.copy(alpha = 0.7f), fontSize = 11.sp)
    }
}

@Composable
private fun HistoryLine(icon: String, color: Color, time: String, text: String) {
    Row(verticalAlignment = Alignment.Top) {
        Text(icon, color = color, modifier = Modifier.width(22.dp))
        Text(time, color = Soft, fontSize = 13.sp, modifier = Modifier.width(72.dp))
        Text(text, fontSize = 13.sp, modifier = Modifier.weight(1f))
    }
}

// ── Test : événement synthétique pour `POST /api/simulate` ────────────────

object ScenarioSimulation {
    private fun opposite(v: Any?): Any = when (v) {
        is Boolean -> !v
        "ON" -> "OFF"; "OFF" -> "ON"; "OPEN" -> "CLOSE"; "CLOSE" -> "OPEN"
        is Number -> v.toDouble() + 1
        else -> "__avant__"
    }

    fun crossing(op: String, value: Any?): Pair<Any, Any> {
        if (value is Number) {
            val v = value.toDouble()
            when (op) {
                "lt" -> return (v + 1) to (v - 1)
                "lte" -> return (v + 1) to v
                "gt" -> return (v - 1) to (v + 1)
                "gte" -> return (v - 1) to v
            }
        }
        return opposite(value) to (value ?: JSONObject.NULL)
    }

    fun event(trigger: JSONObject, at: Instant = Instant.now()): JSONObject {
        val kind = trigger.optString("kind", "manual.only")
        val payload = JSONObject()
        val event = JSONObject().put("kind", kind).put("key", "sim:${at.toEpochMilli()}").put("at", at.toString())
        when (kind) {
            "device.changed" -> {
                val property = trigger.optString("property", "state").ifBlank { "state" }
                val (before, after) = crossing(trigger.optString("operator", "eq"), trigger.opt("value"))
                payload.put("deviceId", trigger.optString("deviceId"))
                    .put("previous", JSONObject().put(property, before)).put("current", JSONObject().put(property, after))
            }
            "return.motion" -> {
                event.put("kind", "device.changed")
                payload.put("deviceId", trigger.optString("deviceId")).put("liveOccupancy", true)
                    .put("previous", JSONObject().put("occupancy", false)).put("current", JSONObject().put("occupancy", true))
            }
            "network.enter", "network.leave" -> payload.put("networkDeviceId", trigger.optString("networkDeviceId"))
            "network.quiet_departure" -> {
                val since = at.minusSeconds(20 * 60).toString()
                payload.put("networkDeviceId", trigger.optString("networkDeviceId")).put("missingSince", since).put("lastSeen", since)
            }
            "clock.at" -> payload.put("time", trigger.optString("time", "12:00"))
                .put("profile", if (trigger.optString("profile") == "weekend") "weekend" else "weekday")
            "sunrise", "sunset" -> payload.put("offsetMinutes", trigger.optInt("offsetMinutes", 0))
            "light.turned_on", "sensor.lux" -> payload.put("deviceId", trigger.optString("deviceId"))
        }
        return event.put("payload", payload)
    }
}
