package fr.homedomotic.mobile

import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import fr.homedomotic.mobile.scenario.*
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Ink
import fr.homedomotic.mobile.ui.theme.Soft
import kotlinx.coroutines.delay
import org.json.JSONObject

private const val NEW_ID = "nouveau"

private enum class Filter(val label: String) { ACTIVE("Actifs"), ALL("Tous"), OFF("Désactivés"), ARCHIVED("Archivés") }

/**
 * Scénarios : liste (phrase résumé, état, lancement) puis vue timeline Quand / Si / Alors, éditable en place.
 * Formulaires, phrases et bornes viennent du catalogue partagé `scenario-steps.json` (même source que le web).
 */
@Composable
fun ScenarioScreen(state: MobileState, controller: MobileController, advanced: () -> Unit) {
    val context = LocalContext.current
    val catalog = remember { ScenarioCatalog.ensureLoaded(context) }
    if (catalog == null) {
        Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text("Scénarios", style = MaterialTheme.typography.headlineMedium, fontWeight = FontWeight.Bold)
            Text("Catalogue des étapes introuvable dans l’application. Utilisez l’éditeur JSON avancé.", color = Soft)
            OutlinedButton(onClick = advanced) { Text("Éditeur JSON avancé") }
        }
        return
    }
    val env = remember(state.config, state.devices, catalog) { ScenarioEnv.of(state, catalog) }
    val all = state.config.filter { it.kind == "automation" && !it.deleted }
    var openId by rememberSaveable { mutableStateOf<String?>(null) }
    var filter by rememberSaveable { mutableStateOf(Filter.ACTIVE) }
    var query by rememberSaveable { mutableStateOf("") }
    var confirmRun by remember { mutableStateOf<ConfigDocument?>(null) }
    val online = state.source != "Hors ligne"

    val shown = remember(all, filter, query) {
        val q = query.trim()
        all.filter { item ->
            val archived = ScenarioModel.isArchived(item.data)
            val enabled = item.data.optBoolean("enabled", true)
            when (filter) {
                Filter.ACTIVE -> enabled && !archived
                Filter.ALL -> !archived
                Filter.OFF -> !enabled && !archived
                Filter.ARCHIVED -> archived
            }
        }.filter { q.isEmpty() || it.data.optString("name").contains(q, ignoreCase = true) }
            .sortedBy { it.data.optString("name").lowercase() }
    }

    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text("Scénarios", style = MaterialTheme.typography.headlineMedium, fontWeight = FontWeight.Bold)
        state.liveRun?.let { LiveRunPanel(progress = it, onDismiss = { controller.clearLiveRun() }) }
        OutlinedTextField(query, { query = it }, modifier = Modifier.fillMaxWidth(), singleLine = true,
            placeholder = { Text("Rechercher un scénario") }, shape = RoundedCornerShape(999.dp))
        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Filter.entries.forEach { f ->
                FilterChip(selected = filter == f, onClick = { filter = f }, label = { Text(f.label) })
            }
        }
        shown.forEach { item ->
            ScenarioCard(env, item, pinned = item.id in state.pinnedScenarios, canRun = online,
                onOpen = { openId = item.id },
                onToggle = { enabled -> controller.saveScenario(item.id, JSONObject(item.data.toString()).put("enabled", enabled)) },
                onRun = { confirmRun = item })
        }
        if (shown.isEmpty()) Text(
            when {
                query.isNotBlank() -> "Aucun résultat pour « $query »."
                all.isEmpty() -> "Aucun scénario. Créez-en un : « Quand… si… alors… »."
                else -> "Aucun scénario dans ce filtre."
            }, color = Soft,
        )
        Button(onClick = { openId = NEW_ID }, modifier = Modifier.fillMaxWidth(),
            colors = ButtonDefaults.buttonColors(containerColor = Color(0xFFF4F6F8), contentColor = Ink),
            shape = RoundedCornerShape(999.dp)) { Text("+ Nouveau scénario") }
        TextButton(onClick = advanced, modifier = Modifier.fillMaxWidth()) { Text("Éditeur JSON avancé", color = Soft) }
    }

    openId?.let { id ->
        val item = all.firstOrNull { it.id == id }
        if (id != NEW_ID && item == null) { openId = null; return@let }
        ScenarioDetail(env, state, controller, item, onClose = { openId = null }, onOpen = { openId = it },
            onRun = { confirmRun = it }, advanced = { openId = null; advanced() })
    }
    confirmRun?.let { item ->
        AlertDialog(onDismissRequest = { confirmRun = null },
            title = { Text("Lancer « ${item.data.optString("name")} » ?") },
            text = { Text("Les actions seront envoyées aux appareils (les conditions s’appliquent). Hors ligne, la demande attend le retour du Pi.") },
            confirmButton = { Button(onClick = { controller.runScenario(item); confirmRun = null }) { Text("Lancer") } },
            dismissButton = { TextButton(onClick = { confirmRun = null }) { Text("Annuler") } })
    }
}

@Composable
private fun ScenarioCard(env: ScenarioEnv, item: ConfigDocument, pinned: Boolean, canRun: Boolean,
                         onOpen: () -> Unit, onToggle: (Boolean) -> Unit, onRun: () -> Unit) {
    val data = item.data
    val enabled = data.optBoolean("enabled", true)
    val summary = remember(data.toString(), env) { ScenarioSentence.summary(env.catalog, data, env.names) }
    Surface(shape = RoundedCornerShape(18.dp), color = Surface1, modifier = Modifier.fillMaxWidth().clickable(onClick = onOpen)) {
        Column(Modifier.padding(horizontal = 16.dp, vertical = 12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(data.optString("name", "Scénario"), style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
                Switch(checked = enabled, onCheckedChange = onToggle)
            }
            Text(summary, color = Soft, fontSize = 13.sp, maxLines = 4)
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(buildString {
                    append(if (enabled) "Actif" else "Désactivé")
                    if (ScenarioModel.isManual(data)) append(" · manuel")
                    if (pinned) append(" · épinglé")
                    append(" · ${ScenarioModel.triggers(data).size} décl. · ${ScenarioModel.actions(data).size} action(s)")
                }, color = if (enabled) Color(0xFFBDEBDC) else Soft, fontSize = 12.sp, modifier = Modifier.weight(1f))
                if (enabled) FilledIconButton(onClick = onRun, enabled = canRun,
                    colors = IconButtonDefaults.filledIconButtonColors(containerColor = Gold)) {
                    Icon(Icons.Filled.PlayArrow, contentDescription = "Lancer", tint = Ink)
                }
            }
        }
    }
}

/** Vue d’un scénario : timeline éditable, test, historique, barre d’enregistrement. */
@Composable
private fun ScenarioDetail(env: ScenarioEnv, state: MobileState, controller: MobileController, item: ConfigDocument?,
                           onClose: () -> Unit, onOpen: (String) -> Unit, onRun: (ConfigDocument) -> Unit, advanced: () -> Unit) {
    val original = remember(item?.id, item?.editedAt) {
        ScenarioModel.normalize(item?.data ?: ScenarioModel.empty())
    }
    var draft by remember(item?.id, item?.editedAt) { mutableStateOf(original) }
    var highlight by remember(item?.id) { mutableStateOf<List<Any>?>(null) }
    var confirmClose by remember { mutableStateOf(false) }
    var confirmDelete by remember { mutableStateOf(false) }
    var simTrigger by remember(item?.id) { mutableIntStateOf(0) }
    val dirty = draft.toString() != original.toString()
    val problems = ScenarioModel.validate(env.catalog, draft) + ScenarioDraftValidator.unknownKinds(env.catalog, draft)
    val history = state.scenarioHistory.takeIf { state.scenarioHistoryId == item?.id }
    val ignored = history?.optString("ignoredByEngine")?.ifBlank { null }?.takeIf { history.has("ignoredByEngine") && !history.isNull("ignoredByEngine") }
    val pinned = item != null && item.id in state.pinnedScenarios

    LaunchedEffect(item?.id) {
        controller.clearScenarioSimulation()
        val id = item?.id ?: return@LaunchedEffect
        while (true) { controller.loadScenarioHistory(id); delay(8000) }
    }

    fun close() { if (dirty) confirmClose = true else onClose() }
    fun save() {
        controller.saveScenario(item?.id, ScenarioModel.normalize(draft)) { savedId -> if (item == null) onOpen(savedId) }
    }

    Dialog(onDismissRequest = ::close, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Surface(color = Ink, modifier = Modifier.fillMaxSize()) {
            Column(Modifier.fillMaxSize()) {
                Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        TextButton(onClick = ::close) { Text("← Scénarios") }
                        Spacer(Modifier.weight(1f))
                        Text(if (draft.optBoolean("enabled", true)) "Actif" else "Désactivé", color = Soft, fontSize = 13.sp)
                        Switch(checked = draft.optBoolean("enabled", true), onCheckedChange = { draft = ScenarioModel.copy(draft).put("enabled", it) },
                            modifier = Modifier.padding(start = 8.dp))
                    }
                    OutlinedTextField(draft.optString("name"), { draft = ScenarioModel.copy(draft).put("name", it) },
                        label = { Text("Nom") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    Text(ScenarioSentence.summary(env.catalog, draft, env.names), color = Soft, fontSize = 14.sp)
                    ignored?.let {
                        Surface(color = Color(0x33FFD39A), shape = RoundedCornerShape(12.dp)) {
                            Text("⚠ $it", modifier = Modifier.padding(12.dp), fontSize = 13.sp)
                        }
                    }
                    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (item != null) Button(onClick = { onRun(item) }, enabled = !dirty && state.source != "Hors ligne") { Text("▶ Lancer") }
                        OutlinedButton(onClick = {
                            val triggers = ScenarioModel.triggers(draft)
                            val trigger = triggers.getOrNull(simTrigger) ?: triggers.firstOrNull() ?: JSONObject().put("kind", "manual.only")
                            controller.simulateScenario(ScenarioModel.normalize(draft), ScenarioSimulation.event(trigger))
                        }, enabled = problems.isEmpty()) { Text("🧪 Tester") }
                        if (item != null) {
                            OutlinedButton(onClick = { controller.duplicateScenario(item); onClose() }) { Text("Dupliquer") }
                            OutlinedButton(onClick = { controller.togglePinnedScenario(item.id) }) { Text(if (pinned) "Désépingler" else "Épingler") }
                            OutlinedButton(onClick = {
                                val name = draft.optString("name")
                                draft = if (ScenarioModel.isArchived(draft)) ScenarioModel.copy(draft).put("name", name.replace(Regex("^\\[archivé]\\s*"), ""))
                                else ScenarioModel.copy(draft).put("name", "[archivé] $name".take(100)).put("enabled", false)
                            }) { Text(if (ScenarioModel.isArchived(draft)) "Désarchiver" else "Archiver") }
                            OutlinedButton(onClick = { confirmDelete = true }) { Text("Supprimer", color = Danger) }
                        }
                    }
                    state.scenarioSimulation?.let { sim ->
                        SimulationCard(env, draft, sim, simTrigger, onTrigger = { simTrigger = it }, onClose = { controller.clearScenarioSimulation() })
                        LaunchedEffect(sim) { highlight = pathOf(sim.optJSONArray("blockedBy")) }
                    }
                    ScenarioTimeline(env, draft, highlight, liveMarks(history)) { draft = it }
                    if (item != null) {
                        HorizontalDivider(color = Surface1)
                        ScenarioHistoryPanel(env, draft, history, state.scenarioHistoryError.takeIf { state.scenarioHistoryId == item.id }) { highlight = it }
                    }
                    TextButton(onClick = advanced) { Text("Ouvrir l’éditeur JSON avancé", color = Soft) }
                }
                if (dirty || item == null) SaveBar(problems.map { it.toString() }, isNew = item == null, busy = state.busy,
                    onReset = { draft = original }, onSave = ::save)
            }
        }
    }
    if (confirmClose) AlertDialog(onDismissRequest = { confirmClose = false },
        title = { Text("Quitter sans enregistrer ?") },
        text = { Text("Les modifications de ce scénario seront perdues.") },
        confirmButton = { TextButton(onClick = { confirmClose = false; onClose() }) { Text("Quitter", color = Danger) } },
        dismissButton = { TextButton(onClick = { confirmClose = false }) { Text("Rester") } })
    if (confirmDelete && item != null) AlertDialog(onDismissRequest = { confirmDelete = false },
        title = { Text("Supprimer « ${item.data.optString("name")} » ?") },
        text = { Text("Le scénario ne se déclenchera plus. Pour le garder de côté, préférez « Archiver ».") },
        confirmButton = { TextButton(onClick = { controller.deleteScenario(item); confirmDelete = false; onClose() }) { Text("Supprimer", color = Danger) } },
        dismissButton = { TextButton(onClick = { confirmDelete = false }) { Text("Annuler") } })
}

@Composable
private fun SaveBar(problems: List<String>, isNew: Boolean, busy: Boolean, onReset: () -> Unit, onSave: () -> Unit) {
    Surface(color = Surface0, tonalElevation = 4.dp, modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(horizontal = 16.dp, vertical = 10.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            problems.take(3).forEach { Text("• $it", color = Color(0xFFFF9FB0), fontSize = 12.sp) }
            if (problems.size > 3) Text("… et ${problems.size - 3} autre(s)", color = Soft, fontSize = 12.sp)
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(if (isNew) "Nouveau scénario" else "Modifications non enregistrées", color = Soft, fontSize = 13.sp, modifier = Modifier.weight(1f))
                if (!isNew) TextButton(onClick = onReset) { Text("Annuler") }
                Button(onClick = onSave, enabled = problems.isEmpty() && !busy) { Text("Enregistrer") }
            }
        }
    }
}

@Composable
private fun SimulationCard(env: ScenarioEnv, draft: JSONObject, sim: JSONObject, trigger: Int, onTrigger: (Int) -> Unit, onClose: () -> Unit) {
    val triggers = ScenarioModel.triggers(draft)
    Surface(shape = RoundedCornerShape(14.dp), color = Surface1, modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("🧪 Test (sans effet sur la maison)", fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
                TextButton(onClick = onClose) { Text("✕") }
            }
            if (triggers.size > 1) ChoiceField("Événement simulé",
                triggers.mapIndexed { i, t -> Choice(i.toString(), ScenarioSentence.step(env.catalog, Section.TRIGGERS, t, env.names)) },
                trigger.toString()) { onTrigger(it.toInt()) }
            if (sim.has("error")) { Text("Erreur : ${sim.optString("error")}", color = Color(0xFFFF9FB0)); return@Column }
            val triggerOk = sim.optBoolean("triggerMatched")
            val condOk = sim.optBoolean("conditionsMatched")
            Text(if (triggerOk) "✓ Le déclencheur est reconnu." else "⊘ Le déclencheur ne correspond pas (événement de test incomplet).", fontSize = 13.sp)
            if (triggerOk) {
                val path = pathOf(sim.optJSONArray("blockedBy"))
                val node = path?.let { ScenarioModel.conditionAt(ScenarioModel.conditions(draft), it) }
                Text(if (condOk) "✓ Les conditions sont réunies en ce moment."
                else "⛔ Bloqué en ce moment par « ${node?.let { ScenarioSentence.condition(env.catalog, it, env.names) } ?: "une condition"} » (encadrée ci-dessous).",
                    color = if (condOk) Color.Unspecified else Color(0xFFFF9FB0), fontSize = 13.sp)
            }
            if (condOk) {
                val actions = sim.optJSONArray("actions")
                Text("Il ferait :", fontSize = 13.sp)
                if (actions == null || actions.length() == 0) Text("  rien (aucune action applicable)", color = Soft, fontSize = 13.sp)
                else for (i in 0 until actions.length()) actions.optJSONObject(i)?.let {
                    Text("  ${i + 1}. ${ScenarioSentence.step(env.catalog, Section.ACTIONS, it, env.names)}", fontSize = 13.sp)
                }
            }
            Text("Les conditions « seulement si » des actions ne sont pas évaluées par le test.", color = Soft, fontSize = 11.sp)
        }
    }
}
