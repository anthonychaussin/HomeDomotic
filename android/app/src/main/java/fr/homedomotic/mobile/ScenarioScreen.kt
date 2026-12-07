package fr.homedomotic.mobile

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.PushPin
import androidx.compose.material.icons.filled.ToggleOff
import androidx.compose.material.icons.filled.ToggleOn
import androidx.compose.material.icons.outlined.PushPin
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.ui.window.Dialog
import fr.homedomotic.mobile.device.stateJson
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft
import org.json.JSONArray
import org.json.JSONObject

@Composable
fun ScenarioScreen(state: MobileState, controller: MobileController, advanced: () -> Unit) {
    val all = state.config.filter { it.kind == "automation" && !it.deleted }
    val archivedCount = all.count(ScenarioLabels::isArchived)
    var showArchived by remember { mutableStateOf(false) }
    val scenarios = if (showArchived) all else all.filterNot(ScenarioLabels::isArchived)
    var creating by remember { mutableStateOf(false) }
    var confirm by remember { mutableStateOf<ConfigDocument?>(null) }
    var deleting by remember { mutableStateOf<ConfigDocument?>(null) }
    var editing by remember { mutableStateOf<ConfigDocument?>(null) }
    var viewing by remember { mutableStateOf<ConfigDocument?>(null) }
    var query by remember { mutableStateOf("") }
    val filtered = remember(scenarios, query) {
        val q = query.trim()
        if (q.isEmpty()) scenarios
        else scenarios.filter { it.data.optString("name").contains(q, ignoreCase = true) }
    }
    Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text("Scénarios", style = MaterialTheme.typography.headlineMedium, fontWeight = FontWeight.Bold)
        state.liveRun?.let { progress ->
            LiveRunPanel(progress = progress, onDismiss = { controller.clearLiveRun() })
        }
        OutlinedTextField(
            value = query,
            onValueChange = { query = it },
            modifier = Modifier.fillMaxWidth(),
            singleLine = true,
            placeholder = { Text("Recherche") },
            shape = RoundedCornerShape(999.dp)
        )
        if (archivedCount > 0) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Checkbox(checked = showArchived, onCheckedChange = { showArchived = it })
                Text("Voir les archivés ($archivedCount)")
            }
        }
        filtered.forEach { item ->
            val data = item.data
            val enabled = data.optBoolean("enabled")
            val pinned = item.id in state.pinnedScenarios
            val manual = ScenarioLabels.isManual(data)
            Surface(
                shape = RoundedCornerShape(18.dp),
                color = Color(0xFF293544),
                modifier = Modifier
                    .fillMaxWidth()
                    .clickable { viewing = item }
            ) {
                Row(
                    Modifier.padding(horizontal = 16.dp, vertical = 14.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(
                            data.optString("name", "Scénario"),
                            style = MaterialTheme.typography.titleMedium,
                            fontWeight = FontWeight.SemiBold
                        )
                        Text(ScenarioLabels.summary(data), color = Soft, fontSize = 13.sp)
                        Text(
                            buildString {
                                append(if (enabled) "Actif" else "Désactivé")
                                if (pinned) append(" · épinglé")
                            },
                            color = if (enabled) Color(0xFFBDEBDC) else Soft,
                            fontSize = 12.sp
                        )
                    }
                    if (manual && enabled) {
                        FilledIconButton(
                            onClick = { confirm = item },
                            enabled = state.source != "Hors ligne",
                            colors = IconButtonDefaults.filledIconButtonColors(containerColor = Gold)
                        ) {
                            Icon(Icons.Filled.PlayArrow, contentDescription = "Lancer", tint = Color(0xFF10151E))
                        }
                    }
                    Text("›", color = Soft, fontSize = 22.sp, modifier = Modifier.padding(start = 4.dp))
                }
            }
        }
        if (filtered.isEmpty()) {
            Text(
                when {
                    scenarios.isNotEmpty() -> "Aucun résultat pour « $query »."
                    all.isNotEmpty() -> "Aucun scénario actif. Activez « Voir les archivés » ou créez-en un."
                    else -> "Aucun scénario. Créez une première routine pour vos appareils."
                }
            )
        }
        Button(
            onClick = { creating = true },
            modifier = Modifier.fillMaxWidth(),
            colors = ButtonDefaults.buttonColors(containerColor = Color(0xFFF4F6F8), contentColor = Color(0xFF10151E)),
            shape = RoundedCornerShape(999.dp)
        ) { Text("+ Ajouter") }
        OutlinedButton(onClick = advanced, modifier = Modifier.fillMaxWidth()) { Text("Éditeur JSON avancé") }
    }
    viewing?.let { item ->
        ScenarioDetailDialog(
            state = state,
            item = item,
            pinned = item.id in state.pinnedScenarios,
            onDismiss = { viewing = null },
            onEdit = { viewing = null; editing = item },
            onRun = { viewing = null; confirm = item },
            onToggle = {
                controller.saveScenario(item.id, JSONObject(item.data.toString()).put("enabled", !item.data.optBoolean("enabled")))
            },
            onPin = { controller.togglePinnedScenario(item.id) },
            onDuplicate = { controller.duplicateScenario(item); viewing = null },
            onDelete = { viewing = null; deleting = item }
        )
    }
    confirm?.let { item -> AlertDialog(onDismissRequest = { confirm = null },
        title = { Text("Lancer ${item.data.optString("name")} ?") },
        text = { Text("Les actions seront envoyées aux appareils. Hors ligne, la demande attendra le retour du Pi jusqu’à son annulation.") },
        confirmButton = { Button(onClick = { controller.runScenario(item); confirm = null }) { Text("Confirmer") } },
        dismissButton = { TextButton(onClick = { confirm = null }) { Text("Annuler") } }) }
    deleting?.let { item -> AlertDialog(onDismissRequest = { deleting = null },
        title = { Text("Supprimer ${item.data.optString("name")} ?") },
        text = { Text("Le scénario ne se déclenchera plus et ne pourra plus être lancé.") },
        confirmButton = { TextButton(onClick = { controller.deleteScenario(item); deleting = null }) { Text("Supprimer") } },
        dismissButton = { TextButton(onClick = { deleting = null }) { Text("Annuler") } }) }
    if (creating) {
        val template = remember { ConfigDocument("new", "automation", JSONObject().put("schemaVersion", 1)
            .put("name", "Nouveau scénario").put("enabled", false)
            .put("trigger", freshTrigger("clock.at")).put("conditions", JSONObject().put("all", JSONArray()))
            .put("actions", JSONArray().put(JSONObject().put("kind", "home.lights.off"))), "", false, "") }
        ScenarioEditorDialog(state, template, onDismiss = { creating = false }, onSave = { data ->
            controller.saveScenario(null, data); creating = false
        }, advanced = { creating = false; advanced() })
    }
    editing?.let { item -> ScenarioEditorDialog(state, item, onDismiss = { editing = null }, onSave = { data ->
        controller.saveScenario(item.id, data); editing = null
    }, advanced = { editing = null; advanced() }) }
}

@Composable
private fun ScenarioDetailDialog(
    state: MobileState,
    item: ConfigDocument,
    pinned: Boolean,
    onDismiss: () -> Unit,
    onEdit: () -> Unit,
    onRun: () -> Unit,
    onToggle: () -> Unit,
    onPin: () -> Unit,
    onDuplicate: () -> Unit,
    onDelete: () -> Unit
) {
    val data = item.data
    val triggers = ScenarioLabels.triggers(data)
    val actions = data.optJSONArray("actions") ?: JSONArray()
    Dialog(onDismissRequest = onDismiss) {
        Surface(
            shape = RoundedCornerShape(20.dp),
            color = Color(0xFF1D2632),
            modifier = Modifier.fillMaxWidth().fillMaxHeight(0.85f)
        ) {
            Column(
                Modifier.padding(18.dp).verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(12.dp)
            ) {
                Text(data.optString("name", "Scénario"), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
                Text(ScenarioLabels.summary(data), color = Soft, fontSize = 13.sp)
                Text(if (data.optBoolean("enabled")) "Actif" else "Désactivé", color = Soft)
                triggers.forEachIndexed { index, trigger ->
                    ScenarioStepRow(if (index == 0) "Quand" else "Ou", ScenarioLabels.triggerStep(state, trigger))
                }
                (0 until actions.length()).forEach { index ->
                    val action = actions.optJSONObject(index) ?: return@forEach
                    ScenarioStepRow(
                        if (index == 0) "Alors" else "Puis",
                        ScenarioLabels.actionStep(state, action)
                    )
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                    if (ScenarioLabels.isManual(data) && data.optBoolean("enabled")) {
                        Button(onClick = onRun, enabled = state.source != "Hors ligne") { Text("Lancer") }
                    }
                    Button(onClick = onEdit) { Text("Éditer") }
                    TextButton(onClick = onDismiss) { Text("Fermer") }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(4.dp), modifier = Modifier.fillMaxWidth()) {
                    ScenarioIconAction(
                        icon = if (data.optBoolean("enabled")) Icons.Filled.ToggleOn else Icons.Filled.ToggleOff,
                        label = if (data.optBoolean("enabled")) "Désactiver" else "Activer",
                        onClick = onToggle
                    )
                    ScenarioIconAction(
                        icon = if (pinned) Icons.Filled.PushPin else Icons.Outlined.PushPin,
                        label = if (pinned) "Désépingler" else "Épingler",
                        onClick = onPin
                    )
                    ScenarioIconAction(icon = Icons.Filled.ContentCopy, label = "Dupliquer", onClick = onDuplicate)
                    ScenarioIconAction(icon = Icons.Filled.Delete, label = "Supprimer", tint = Danger, onClick = onDelete)
                }
            }
        }
    }
}

@Composable
private fun ScenarioStepRow(eyebrow: String, step: ScenarioStepView) {
    Surface(shape = RoundedCornerShape(14.dp), color = Color(0xFF293544), modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(horizontal = 14.dp, vertical = 12.dp), verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Text(eyebrow, color = Soft, fontSize = 12.sp)
            Text(step.title, fontWeight = FontWeight.SemiBold)
            if (step.detail.isNotBlank()) Text(step.detail, color = Soft, fontSize = 13.sp)
        }
    }
}

@Composable
private fun ScenarioIconAction(
    icon: ImageVector,
    label: String,
    enabled: Boolean = true,
    tint: Color = LocalContentColor.current,
    onClick: () -> Unit
) {
    IconButton(
        onClick = onClick,
        enabled = enabled,
        modifier = Modifier.semantics { contentDescription = label }
    ) {
        Icon(imageVector = icon, contentDescription = label, tint = if (enabled) tint else tint.copy(alpha = 0.38f))
    }
}

@Composable
private fun SimpleChoice(items: List<String>, selected: String, label: (String) -> String = { it }, onChoice: (String) -> Unit) {
    var expanded by remember { mutableStateOf(false) }
    Box {
        OutlinedButton(onClick = { expanded = true }) { Text(label(selected.ifBlank { items.firstOrNull() ?: "Choisir" })) }
        DropdownMenu(expanded = expanded, onDismissRequest = { expanded = false }) {
            items.forEach { item -> DropdownMenuItem(text = { Text(label(item)) }, onClick = { onChoice(item); expanded = false }) }
        }
    }
}

@Composable
private fun ScenarioEditorDialog(state: MobileState, item: ConfigDocument, onDismiss: () -> Unit,
                                 onSave: (JSONObject) -> Unit, advanced: () -> Unit) {
    var draft by remember(item.id) { mutableStateOf(JSONObject(item.data.toString())) }
    var validationError by remember(item.id) { mutableStateOf<String?>(null) }
    fun update(change: (JSONObject) -> Unit) { draft = JSONObject(draft.toString()).also(change) }
    Dialog(onDismissRequest = onDismiss) {
        Surface(shape = RoundedCornerShape(20.dp), color = Color(0xFF1D2632), modifier = Modifier.fillMaxWidth().fillMaxHeight(0.92f)) {
            Column(Modifier.padding(18.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(if (item.id == "new") "Créer un scénario" else draft.optString("name", "Scénario"), style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.Bold)
                OutlinedTextField(draft.optString("name"), { name -> update { it.put("name", name) } },
                    label = { Text("Nom") }, modifier = Modifier.fillMaxWidth())
                Row {
                    Text("Actif", modifier = Modifier.weight(1f))
                    Switch(checked = draft.optBoolean("enabled"), onCheckedChange = { enabled -> update { it.put("enabled", enabled) } })
                }
                Text("Déclencheurs", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                Text("Quand l’un de ces événements se produit", color = Soft, fontSize = 13.sp)
                val triggerList = ScenarioLabels.triggers(draft).ifEmpty { listOf(JSONObject().put("kind", "manual.only")) }
                triggerList.forEachIndexed { index, trigger ->
                    Surface(shape = RoundedCornerShape(14.dp), color = Color(0xFF293544), modifier = Modifier.fillMaxWidth()) {
                        Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            Text(if (index == 0) "Quand" else "Ou", color = Soft, fontSize = 12.sp)
                            TriggerForm(trigger, state) { changed -> update { root ->
                                val array = JSONArray()
                                triggerList.forEachIndexed { i, t -> array.put(if (i == index) changed else t) }
                                root.put("triggers", array)
                                root.put("trigger", array.getJSONObject(0))
                            } }
                            if (triggerList.size > 1) TextButton(onClick = { update { root ->
                                val array = JSONArray()
                                triggerList.forEachIndexed { i, t -> if (i != index) array.put(t) }
                                root.put("triggers", array)
                                root.put("trigger", array.getJSONObject(0))
                            } }) { Text("Retirer ce déclencheur") }
                        }
                    }
                }
                if (triggerList.size < 10) OutlinedButton(onClick = { update { root ->
                    val array = JSONArray()
                    triggerList.forEach { array.put(it) }
                    array.put(freshTrigger("device.changed"))
                    root.put("triggers", array)
                    root.put("trigger", array.getJSONObject(0))
                } }, colors = ButtonDefaults.outlinedButtonColors(contentColor = Gold)) { Text("+ Ajouter un déclencheur") }
                Text("Conditions", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                Text("Et seulement si ces conditions sont réunies", color = Soft, fontSize = 13.sp)
                val conditions = draft.optJSONObject("conditions") ?: JSONObject().put("all", JSONArray())
                ConditionForm(conditions, state, 0) { changed -> update { it.put("conditions", changed) } }
                Text("Actions", style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                Text("Alors déclenche une ou plusieurs actions", color = Soft, fontSize = 13.sp)
                val actions = draft.optJSONArray("actions") ?: JSONArray()
                (0 until actions.length()).forEach { index ->
                    val action = actions.optJSONObject(index) ?: JSONObject()
                    if (index > 0) Text("puis", color = Soft, fontSize = 12.sp, modifier = Modifier.padding(start = 8.dp))
                    Surface(shape = RoundedCornerShape(14.dp), color = Color(0xFF293544), modifier = Modifier.fillMaxWidth()) {
                        Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            Text(if (index == 0) "Alors" else "Puis", color = Soft, fontSize = 12.sp)
                            ActionForm(action, state) { changed -> update { root ->
                                val array = JSONArray(root.optJSONArray("actions")?.toString() ?: "[]")
                                array.put(index, changed); root.put("actions", array)
                            } }
                            if (actions.length() > 1) TextButton(onClick = { update { root ->
                                val array = JSONArray(); (0 until actions.length()).filter { it != index }.forEach { array.put(actions.get(it)) }
                                root.put("actions", array)
                            } }) { Text("Retirer cette action") }
                        }
                    }
                }
                if (actions.length() < 20) OutlinedButton(onClick = { update { root ->
                    val array = JSONArray(root.optJSONArray("actions")?.toString() ?: "[]")
                    array.put(JSONObject().put("kind", "home.lights.off")); root.put("actions", array)
                } }, colors = ButtonDefaults.outlinedButtonColors(contentColor = Gold)) { Text("+ Ajouter une action") }
                OutlinedButton(onClick = advanced) { Text("Éditeur JSON avancé") }
                validationError?.let { Text(it, color = MaterialTheme.colorScheme.error) }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    TextButton(onClick = onDismiss) { Text("Annuler") }
                    Button(onClick = {
                        val result = runCatching { ScenarioDraftValidator.validate(draft) }
                        validationError = result.exceptionOrNull()?.message
                        if (result.isSuccess) onSave(draft)
                    }, enabled = draft.optString("name").trim().isNotEmpty() && actions.length() > 0) { Text("Enregistrer") }
                }
            }
        }
    }
}

private fun freshTrigger(kind: String): JSONObject = when (kind) {
    "device.changed" -> JSONObject().put("kind", kind).put("deviceId", "").put("property", "state").put("operator", "eq").put("value", "ON")
    "network.enter", "network.leave", "network.quiet_departure" -> JSONObject().put("kind", kind).put("networkDeviceId", "")
    "clock.at" -> JSONObject().put("kind", kind).put("time", "18:00").put("profile", "all")
    "sunrise", "sunset" -> JSONObject().put("kind", kind).put("offsetMinutes", 0)
    "light.turned_on", "sensor.lux", "return.motion" -> JSONObject().put("kind", kind).put("deviceId", "")
    "manual.only", "solar.check" -> JSONObject().put("kind", kind)
    else -> JSONObject().put("kind", kind)
}

@Composable
private fun TriggerForm(trigger: JSONObject, state: MobileState, onChange: (JSONObject) -> Unit) {
    fun set(key: String, value: Any) = onChange(JSONObject(trigger.toString()).put(key, value))
    val kinds = listOf(
        "device.changed", "network.enter", "network.leave", "network.quiet_departure",
        "clock.at", "sunrise", "sunset", "light.turned_on", "sensor.lux", "return.motion",
        "manual.only", "solar.check", "weather.updated", "mode.changed"
    )
    SimpleChoice(kinds, trigger.optString("kind"), { ScenarioLabels.triggerLabel(it) }) { onChange(freshTrigger(it)) }
    when (trigger.optString("kind")) {
        "device.changed" -> {
            DeviceChoice(state, trigger.optString("deviceId")) { id ->
                val props = guidedReadableProps(state, id)
                onChange(
                    JSONObject(trigger.toString()).put("deviceId", id)
                        .put("property", props.firstOrNull() ?: "state")
                )
            }
            GuidedPropertyChoice(state, trigger.optString("deviceId"), trigger.optString("property"), writable = false) {
                set("property", it)
            }
            SimpleChoice(listOf("eq", "lt", "lte", "gt", "gte", "neq"), trigger.optString("operator")) { set("operator", it) }
            GuidedValueField(state, trigger.optString("deviceId"), trigger.optString("property"), trigger.opt("value")?.toString() ?: "") {
                set("value", scalar(it))
            }
        }
        "network.enter", "network.leave", "network.quiet_departure" -> {
            val networks = state.config.filter { it.kind == "network_device" && !it.deleted }
            SimpleChoice(networks.map { it.id }, trigger.optString("networkDeviceId"), { id -> networks.firstOrNull { it.id == id }?.data?.optString("name") ?: id }) { set("networkDeviceId", it) }
        }
        "clock.at" -> {
            Field("Heure HH:mm", trigger.optString("time")) { set("time", it) }
            SimpleChoice(listOf("all", "weekday", "weekend"), trigger.optString("profile")) { set("profile", it) }
        }
        "sunrise", "sunset" -> Field("Décalage en minutes", trigger.optInt("offsetMinutes").toString()) { set("offsetMinutes", it.toIntOrNull() ?: 0) }
        "light.turned_on", "sensor.lux", "return.motion" -> DeviceChoice(state, trigger.optString("deviceId")) { set("deviceId", it) }
    }
}

@Composable
private fun ActionForm(action: JSONObject, state: MobileState, onChange: (JSONObject) -> Unit) {
    fun set(key: String, value: Any) = onChange(JSONObject(action.toString()).put(key, value))
    val kinds = listOf(
        "device.set", "room.lights", "home.lights.off", "room.shutters",
        "light.ramp", "light.wake", "mode.set", "wait.event"
    )
    SimpleChoice(kinds, action.optString("kind"), {
        when (it) {
            "device.set" -> "Appareil"
            "room.lights" -> "Lumières pièce"
            "home.lights.off" -> "Éteindre maison"
            "room.shutters" -> "Volets pièce"
            "light.ramp" -> "Rampe"
            "light.wake" -> "Réveil lumineux"
            "mode.set" -> "Mode"
            "wait.event" -> "Attendre un événement"
            else -> it
        }
    }) { kind -> onChange(when (kind) {
        "device.set" -> JSONObject().put("kind", kind).put("deviceId", state.devices.firstOrNull()?.id ?: "").put("property", "state").put("value", "ON")
        "room.lights", "room.shutters" -> JSONObject().put("kind", kind).put("roomId", state.config.firstOrNull { it.kind == "room" && !it.deleted }?.id ?: "")
            .put("state", if (kind == "room.lights") "ON" else "OPEN")
        "light.ramp", "light.wake" -> JSONObject().put("kind", kind).put("deviceId", state.devices.firstOrNull()?.id ?: "").put("from", if (kind == "light.wake") 1 else 0).put("to", 254).put("minutes", 10)
        "mode.set" -> JSONObject().put("kind", kind).put("value", "home")
        "wait.event" -> JSONObject().put("kind", kind).put("awaitKind", "device.changed")
            .put("deviceId", state.devices.firstOrNull()?.id ?: "").put("property", "occupancy")
            .put("operator", "eq").put("value", true).put("timeoutMinutes", 120).put("onTimeout", "abort")
        else -> JSONObject().put("kind", kind)
    }) }
    when (action.optString("kind")) {
        "device.set" -> {
            DeviceChoice(state, action.optString("deviceId")) { id ->
                val props = guidedWritableProps(state, id)
                onChange(
                    JSONObject(action.toString()).put("deviceId", id)
                        .put("property", props.firstOrNull() ?: "state")
                )
            }
            GuidedPropertyChoice(state, action.optString("deviceId"), action.optString("property"), writable = true) {
                set("property", it)
            }
            GuidedValueField(state, action.optString("deviceId"), action.optString("property"), action.opt("value")?.toString() ?: "") {
                set("value", scalar(it))
            }
        }
        "room.lights", "room.shutters" -> {
            RoomChoice(state, action.optString("roomId")) { set("roomId", it) }
            SimpleChoice(if (action.optString("kind") == "room.lights") listOf("ON", "OFF") else listOf("OPEN", "CLOSE"), action.optString("state")) { set("state", it) }
        }
        "light.ramp", "light.wake" -> {
            DeviceChoice(state, action.optString("deviceId")) { set("deviceId", it) }
            listOf("from", "to", "minutes").forEach { key -> Field(key, action.optInt(key).toString()) { set(key, it.toIntOrNull() ?: 0) } }
        }
        "mode.set" -> SimpleChoice(listOf("home", "away", "weekday", "weekend"), action.optString("value")) { set("value", it) }
        "wait.event" -> {
            val awaitKinds = listOf("device.changed", "network.enter", "network.leave", "light.turned_on", "return.motion")
            SimpleChoice(awaitKinds, action.optString("awaitKind"), { ScenarioLabels.triggerLabel(it) }) { kind ->
                onChange(when (kind) {
                    "device.changed" -> JSONObject().put("kind", "wait.event").put("awaitKind", kind)
                        .put("deviceId", state.devices.firstOrNull()?.id ?: "").put("property", "occupancy")
                        .put("operator", "eq").put("value", true).put("timeoutMinutes", action.optInt("timeoutMinutes", 120))
                        .put("onTimeout", action.optString("onTimeout", "abort"))
                    "network.enter", "network.leave" -> JSONObject().put("kind", "wait.event").put("awaitKind", kind)
                        .put("networkDeviceId", state.config.firstOrNull { it.kind == "network_device" && !it.deleted }?.id ?: "")
                        .put("timeoutMinutes", action.optInt("timeoutMinutes", 120))
                        .put("onTimeout", action.optString("onTimeout", "abort"))
                    else -> JSONObject().put("kind", "wait.event").put("awaitKind", kind)
                        .put("deviceId", state.devices.firstOrNull()?.id ?: "")
                        .put("timeoutMinutes", action.optInt("timeoutMinutes", 120))
                        .put("onTimeout", action.optString("onTimeout", "abort"))
                })
            }
            when (action.optString("awaitKind")) {
                "device.changed" -> {
                    DeviceChoice(state, action.optString("deviceId")) { set("deviceId", it) }
                    Field("Propriété", action.optString("property")) { set("property", it) }
                    SimpleChoice(listOf("eq", "lt", "lte", "gt", "gte"), action.optString("operator")) { set("operator", it) }
                    Field("Valeur", action.opt("value")?.toString() ?: "") { set("value", scalar(it)) }
                }
                "network.enter", "network.leave" -> {
                    val networks = state.config.filter { it.kind == "network_device" && !it.deleted }
                    SimpleChoice(networks.map { it.id }, action.optString("networkDeviceId"), { id -> networks.firstOrNull { it.id == id }?.data?.optString("name") ?: id }) { set("networkDeviceId", it) }
                }
                "light.turned_on", "return.motion" -> DeviceChoice(state, action.optString("deviceId")) { set("deviceId", it) }
            }
            Field("Délai max (minutes)", action.optInt("timeoutMinutes", 120).toString()) { set("timeoutMinutes", it.toIntOrNull() ?: 120) }
            SimpleChoice(listOf("abort", "continue"), action.optString("onTimeout", "abort"), {
                if (it == "continue") "Continuer" else "Annuler"
            }) { set("onTimeout", it) }
        }
    }
}

@Composable
private fun DeviceChoice(state: MobileState, selected: String, onChange: (String) -> Unit) =
    SimpleChoice(state.devices.map { it.id }, selected, { id -> state.devices.firstOrNull { it.id == id }?.name ?: id }, onChange)

@Composable
private fun RoomChoice(state: MobileState, selected: String, onChange: (String) -> Unit) {
    val rooms = state.config.filter { it.kind == "room" && !it.deleted }
    SimpleChoice(rooms.map { it.id }, selected, { id -> rooms.firstOrNull { it.id == id }?.data?.optString("name") ?: id }, onChange)
}

@Composable
private fun Field(label: String, value: String, onChange: (String) -> Unit) =
    OutlinedTextField(value, onChange, label = { Text(label) }, modifier = Modifier.fillMaxWidth())

private fun scalar(text: String): Any {
    val trimmed = text.trim()
    if (trimmed == "true") return true
    if (trimmed == "false") return false
    trimmed.toDoubleOrNull()?.let { return it }
    if (trimmed.startsWith("{")) return runCatching { JSONObject(trimmed) }.getOrDefault(trimmed)
    return trimmed
}

@Composable
private fun ConditionForm(condition: JSONObject, state: MobileState, depth: Int, onChange: (JSONObject) -> Unit) {
    if (depth > 5) { Text("Conditions trop imbriquées : utilisez l’éditeur avancé."); return }
    val group = when {
        condition.has("all") -> "all"
        condition.has("any") -> "any"
        condition.has("not") -> "not"
        else -> "leaf"
    }
    SimpleChoice(listOf("all", "any", "not", "leaf"), group) { choice -> onChange(when (choice) {
        "all", "any" -> JSONObject().put(choice, JSONArray())
        "not" -> JSONObject().put("not", JSONObject().put("kind", "sun.after"))
        else -> JSONObject().put("kind", "sun.after")
    }) }
    when (group) {
        "all", "any" -> {
            val children = condition.optJSONArray(group) ?: JSONArray()
            (0 until children.length()).forEach { index ->
                Surface(color = Color(0xFF293544), shape = RoundedCornerShape(12.dp)) {
                    Column(Modifier.padding(10.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Text("Condition ${index + 1}")
                        ConditionForm(children.optJSONObject(index) ?: JSONObject(), state, depth + 1) { changed ->
                            val next = JSONArray(children.toString()).put(index, changed)
                            onChange(JSONObject().put(group, next))
                        }
                        TextButton(onClick = {
                            val next = JSONArray(); (0 until children.length()).filter { it != index }.forEach { next.put(children.get(it)) }
                            onChange(JSONObject().put(group, next))
                        }) { Text("Retirer") }
                    }
                }
            }
            if (children.length() < 20) OutlinedButton(onClick = {
                onChange(JSONObject().put(group, JSONArray(children.toString()).put(JSONObject().put("kind", "sun.after"))))
            }) { Text("Ajouter une condition") }
        }
        "not" -> ConditionForm(condition.optJSONObject("not") ?: JSONObject(), state, depth + 1) {
            onChange(JSONObject().put("not", it))
        }
        else -> PredicateForm(condition, state, onChange)
    }
}

@Composable
private fun PredicateForm(condition: JSONObject, state: MobileState, onChange: (JSONObject) -> Unit) {
    fun set(key: String, value: Any) = onChange(JSONObject(condition.toString()).put(key, value))
    val kinds = listOf("device.value", "weather.value", "mode", "day.profile", "network.presence", "room.presence", "sun.after", "time.window")
    SimpleChoice(kinds, condition.optString("kind")) { kind -> onChange(when (kind) {
        "device.value" -> JSONObject().put("kind", kind).put("deviceId", state.devices.firstOrNull()?.id ?: "")
            .put("property", "state").put("operator", "eq").put("value", "ON")
        "weather.value" -> JSONObject().put("kind", kind).put("property", "temperature_2m").put("operator", "lt").put("value", 20)
        "mode" -> JSONObject().put("kind", kind).put("value", "home")
        "day.profile" -> JSONObject().put("kind", kind).put("value", "weekday")
        "network.presence" -> JSONObject().put("kind", kind).put("networkDeviceId", state.config.firstOrNull { it.kind == "network_device" }?.id ?: "")
            .put("value", "present")
        "room.presence" -> JSONObject().put("kind", kind).put("roomId", state.config.firstOrNull { it.kind == "room" }?.id ?: "")
        "time.window" -> JSONObject().put("kind", kind).put("start", "18:00").put("end", "22:00")
        else -> JSONObject().put("kind", kind)
    }) }
    when (condition.optString("kind")) {
        "device.value", "weather.value" -> {
            if (condition.optString("kind") == "device.value") {
                DeviceChoice(state, condition.optString("deviceId")) { id ->
                    val props = guidedReadableProps(state, id)
                    onChange(
                        JSONObject(condition.toString()).put("deviceId", id)
                            .put("property", props.firstOrNull() ?: condition.optString("property"))
                    )
                }
                GuidedPropertyChoice(state, condition.optString("deviceId"), condition.optString("property"), writable = false) {
                    set("property", it)
                }
            } else {
                Field("Propriété", condition.optString("property")) { set("property", it) }
            }
            SimpleChoice(listOf("eq", "lt", "lte", "gt", "gte", "neq"), condition.optString("operator")) { set("operator", it) }
            GuidedValueField(state, condition.optString("deviceId"), condition.optString("property"), condition.opt("value")?.toString() ?: "") {
                set("value", scalar(it))
            }
        }
        "mode" -> SimpleChoice(listOf("home", "away", "weekday", "weekend"), condition.optString("value")) { set("value", it) }
        "day.profile" -> SimpleChoice(listOf("weekday", "weekend", "away"), condition.optString("value")) { set("value", it) }
        "network.presence" -> {
            val networks = state.config.filter { it.kind == "network_device" && !it.deleted }
            SimpleChoice(networks.map { it.id }, condition.optString("networkDeviceId"), { id -> networks.firstOrNull { it.id == id }?.data?.optString("name") ?: id }) { set("networkDeviceId", it) }
            SimpleChoice(listOf("present", "absent", "uncertain"), condition.optString("value")) { set("value", it) }
        }
        "room.presence" -> {
            RoomChoice(state, condition.optString("roomId")) { set("roomId", it) }
            Row {
                Text("Depuis le lever du soleil", modifier = Modifier.weight(1f))
                Switch(condition.optBoolean("sinceSunrise"), onCheckedChange = { set("sinceSunrise", it) })
            }
        }
        "time.window" -> {
            Field("Début HH:mm", condition.optString("start")) { set("start", it) }
            Field("Fin HH:mm", condition.optString("end")) { set("end", it) }
        }
    }
}

private fun guidedWritableProps(state: MobileState, deviceId: String): List<String> {
    val device = state.devices.firstOrNull { it.id == deviceId } ?: return emptyList()
    return fr.homedomotic.mobile.device.parseCapabilities(device.capabilities)
        .filter { it.canWrite && it.property !in setOf("action", "click", "button", "pin_code") }
        .filter { it.type !in setOf("list", "text") }
        .map { it.property }
        .distinct()
}

private fun guidedReadableProps(state: MobileState, deviceId: String): List<String> {
    val device = state.devices.firstOrNull { it.id == deviceId } ?: return emptyList()
    val caps = fr.homedomotic.mobile.device.parseCapabilities(device.capabilities)
    val fromCaps = caps.map { it.property }
    val fromState = device.stateJson().keys().asSequence().toList()
    return (fromCaps + fromState)
        .filter { it !in setOf("linkquality", "update", "update_available", "update_state", "last_seen", "elapsed") }
        .distinct()
}

@Composable
private fun GuidedPropertyChoice(
    state: MobileState,
    deviceId: String,
    selected: String,
    writable: Boolean,
    onPick: (String) -> Unit
) {
    val props = if (writable) guidedWritableProps(state, deviceId) else guidedReadableProps(state, deviceId)
    if (props.isNotEmpty()) {
        SimpleChoice(props, selected, { capabilityScenarioLabel(it) }, onPick)
    } else {
        Field("Propriété (avancé)", selected, onPick)
    }
}

@Composable
private fun GuidedValueField(
    state: MobileState,
    deviceId: String,
    property: String,
    current: String,
    onChange: (String) -> Unit
) {
    val device = state.devices.firstOrNull { it.id == deviceId }
    val cap = device?.let {
        fr.homedomotic.mobile.device.parseCapabilities(it.capabilities).firstOrNull { c -> c.property == property }
    }
    val values = cap?.values.orEmpty()
    if (values.isNotEmpty()) {
        SimpleChoice(values, current.removeSurrounding("\""), { it }) { onChange(it) }
    } else {
        Field("Valeur", current, onChange)
    }
}

private fun capabilityScenarioLabel(property: String): String = when (property) {
    "state" -> "État"
    "brightness" -> "Luminosité"
    "color_temp" -> "Chaleur de blanc"
    "color" -> "Couleur"
    "position" -> "Ouverture"
    "tilt" -> "Lames"
    "occupancy", "presence" -> "Présence"
    "temperature", "local_temperature" -> "Température"
    "humidity" -> "Humidité"
    "contact" -> "Contact"
    "water_leak" -> "Fuite d'eau"
    "smoke" -> "Fumée"
    "co2" -> "CO₂"
    "system_mode" -> "Mode"
    "occupied_heating_setpoint", "current_heating_setpoint" -> "Consigne"
    "lock_state" -> "Verrouillage"
    "fan_mode" -> "Mode ventilateur"
    "warning", "alarm" -> "Alarme"
    "action" -> "Bouton / action"
    else -> property.replace('_', ' ')
}
