package fr.homedomotic.mobile.ui.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.ClimatePolicy
import fr.homedomotic.mobile.ConfigDocument
import fr.homedomotic.mobile.Device
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.device.DeviceCard
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft
import fr.homedomotic.mobile.ui.theme.SurfaceHigh

data class RoomSection(
    val roomId: String?,
    val name: String,
    val devices: List<Pair<Device, DeviceProfile>>
)

fun buildRoomSections(state: MobileState): List<RoomSection> {
    val rooms = state.config.filter { it.kind == "room" && !it.deleted }
        .sortedBy { it.data.optString("name") }
    val assignments = state.config.filter { it.kind == "assignment" && !it.deleted }
    val byDevice = assignments.associateBy { it.data.optString("deviceId") }
    val grouped = linkedMapOf<String?, MutableList<Pair<Device, DeviceProfile>>>()
    rooms.forEach { grouped[it.id] = mutableListOf() }
    grouped[null] = mutableListOf()
    state.devices.sortedBy { it.name }.forEach { device ->
        if (device.id !in state.favorites) return@forEach
        val assignment = byDevice[device.id]
        val role = assignment?.data?.optString("role")?.ifBlank { null }
        if (role == "remote") return@forEach
        val roomId = assignment?.data?.optString("roomId")?.takeIf { id -> rooms.any { it.id == id } }
        val profile = ClimatePolicy.stripLiveClimate(
            DeviceProfile.resolve(device, role, assignment?.data?.optString("coverPositionScale") == "closure"),
            state.config
        )
        if (profile.hideFromHome) return@forEach
        grouped.getOrPut(roomId) { mutableListOf() }.add(device to profile)
    }
    return buildList {
        rooms.forEach { room ->
            val items = grouped[room.id].orEmpty()
            if (items.isNotEmpty()) add(RoomSection(room.id, room.data.optString("name"), items))
        }
        val orphan = grouped[null].orEmpty()
        if (orphan.isNotEmpty()) add(RoomSection(null, "Non rangés", orphan))
    }
}

@Composable
fun HomeScreen(
    state: MobileState,
    controller: MobileController,
    needsAuth: Boolean,
    onReconnect: () -> Unit,
    onPlan: () -> Unit,
    onMetrics: () -> Unit,
    onIcon: (DeviceProfile) -> Unit,
    onOpen: (String) -> Unit,
    onRunScenario: (ConfigDocument) -> Unit
) {
    val sections = buildRoomSections(state)
    val pinned = state.config.filter {
        it.kind == "automation" && !it.deleted && it.id in state.pinnedScenarios &&
            !fr.homedomotic.mobile.ScenarioLabels.isArchived(it)
    }

    Heading("Accueil", "Vos favoris, par pièce")
    LaunchedEffect(state.home?.id, state.devices.size, state.config.size) {
        controller.seedFavoritesIfNeeded()
    }
    if (needsAuth) Tile {
        Text("Données enregistrées sur ce téléphone", fontWeight = FontWeight.SemiBold)
        Text("Reconnectez-vous pour actualiser et piloter les appareils.", color = Soft)
        Button(onClick = onReconnect) { Text("Se reconnecter") }
    }
    state.liveRun?.let { progress ->
        fr.homedomotic.mobile.LiveRunPanel(progress = progress, onDismiss = { controller.clearLiveRun() })
    }

    if (pinned.isNotEmpty()) {
        Text("Scénarios", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Row(
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            modifier = Modifier.fillMaxWidth()
        ) {
            pinned.forEach { scenario ->
                Surface(
                    onClick = { onRunScenario(scenario) },
                    enabled = state.source != "Hors ligne",
                    shape = RoundedCornerShape(999.dp),
                    color = SurfaceHigh
                ) {
                    Text(
                        scenario.data.optString("name", "Scénario"),
                        modifier = Modifier.padding(horizontal = 16.dp, vertical = 12.dp),
                        fontWeight = FontWeight.SemiBold
                    )
                }
            }
        }
    }

    if (sections.isEmpty()) Tile {
        Text(if (state.favorites.isEmpty()) "Aucun favori" else "Aucun appareil pour le moment.", color = Soft)
        Text(
            if (state.favorites.isEmpty())
                "Ajoutez une étoile sur un appareil (fiche détail) pour l’afficher ici."
            else
                "Associez un appareil Zigbee depuis Plus, ou placez-les sur le plan.",
            color = Soft
        )
        OutlinedButton(onClick = onPlan, modifier = Modifier.fillMaxWidth()) { Text("Ouvrir le plan") }
    }

    sections.forEach { section ->
        Tile {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(section.name, fontSize = 19.sp, fontWeight = FontWeight.SemiBold, modifier = Modifier.weight(1f))
                val lights = section.devices.map { it.second }.filterIsInstance<DeviceProfile.Light>()
                if (lights.isNotEmpty() && section.roomId != null) {
                    TextButton(
                        onClick = { controller.setRoomLights(section.roomId, "OFF") },
                        enabled = state.source != "Hors ligne"
                    ) { Text("Tout éteindre") }
                }
            }
            if (section.roomId == null) {
                Text("Placez ces appareils sur le plan pour les classer par pièce.", color = Soft, fontSize = 13.sp)
            }
            section.devices.chunked(2).forEach { row ->
                Row(
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    row.forEach { (_, profile) ->
                        Box(Modifier.weight(1f)) {
                            DeviceCard(
                                profile = profile,
                                onIconClick = { onIcon(profile) },
                                onOpen = { onOpen(profile.device.id) }
                            )
                        }
                    }
                    if (row.size == 1) Spacer(Modifier.weight(1f))
                }
            }
        }
    }

    Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.fillMaxWidth()) {
        Surface(
            onClick = onPlan,
            color = SurfaceHigh,
            shape = RoundedCornerShape(16.dp),
            modifier = Modifier.weight(1f)
        ) {
            Column(Modifier.padding(14.dp)) {
                Text("Plan", color = Gold, fontWeight = FontWeight.SemiBold)
                Text("Pièces et placement", color = Soft, fontSize = 12.sp)
            }
        }
        Surface(
            onClick = onMetrics,
            color = SurfaceHigh,
            shape = RoundedCornerShape(16.dp),
            modifier = Modifier.weight(1f)
        ) {
            Column(Modifier.padding(14.dp)) {
                Text("Mesures", color = Gold, fontWeight = FontWeight.SemiBold)
                Text("Courbes T° / humidité", color = Soft, fontSize = 12.sp)
            }
        }
    }
}
