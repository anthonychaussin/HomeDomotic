package fr.homedomotic.mobile.ui.home

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.BatteryAlert
import androidx.compose.material.icons.rounded.Blinds
import androidx.compose.material.icons.rounded.ChevronRight
import androidx.compose.material.icons.rounded.DirectionsWalk
import androidx.compose.material.icons.rounded.Lightbulb
import androidx.compose.material.icons.rounded.Thermostat
import androidx.compose.material.icons.rounded.WaterDrop
import androidx.compose.material.icons.rounded.WifiOff
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.ConfigDocument
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.ScenarioLabels
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.device.DeviceCard
import fr.homedomotic.mobile.ui.mode.ModeBanner
import fr.homedomotic.mobile.ui.rooms.RoomLightButton
import fr.homedomotic.mobile.ui.rooms.buildRooms
import fr.homedomotic.mobile.ui.rooms.climateLabel
import fr.homedomotic.mobile.ui.rooms.houseStats
import fr.homedomotic.mobile.ui.rooms.roomCountsLabel
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Mint
import fr.homedomotic.mobile.ui.theme.OnSurface
import fr.homedomotic.mobile.ui.theme.Soft
import fr.homedomotic.mobile.ui.theme.Surface as SurfaceColor
import fr.homedomotic.mobile.ui.theme.SurfaceHigh

@Composable
fun HomeScreen(
    state: MobileState,
    controller: MobileController,
    needsAuth: Boolean,
    onReconnect: () -> Unit,
    onMode: () -> Unit,
    onRoom: (String?) -> Unit,
    onHealth: () -> Unit,
    onIcon: (DeviceProfile) -> Unit,
    onOpen: (String) -> Unit,
    onRunScenario: (ConfigDocument) -> Unit
) {
    val rooms = buildRooms(state)
    val stats = houseStats(rooms)
    val enabled = state.source != "Hors ligne"
    val pinned = state.config.filter {
        it.kind == "automation" && !it.deleted && it.id in state.pinnedScenarios && !ScenarioLabels.isArchived(it)
    }
    var confirm by remember { mutableStateOf<String?>(null) }

    LaunchedEffect(state.home?.id, state.devices.size, state.config.size) { controller.seedFavoritesIfNeeded() }

    if (needsAuth) Tile {
        Text("Données enregistrées sur ce téléphone", fontWeight = FontWeight.SemiBold)
        Text("Reconnectez-vous pour actualiser et piloter les appareils.", color = Soft)
        Button(onClick = onReconnect) { Text("Se reconnecter") }
    }
    state.liveRun?.let { progress ->
        fr.homedomotic.mobile.LiveRunPanel(progress = progress, onDismiss = { controller.clearLiveRun() })
    }

    ModeBanner(state, onMode)

    stats.alarms.forEach { alarm ->
        Surface(color = Danger.copy(alpha = 0.2f), shape = RoundedCornerShape(14.dp), border = BorderStroke(1.dp, Danger)) {
            Row(Modifier.fillMaxWidth().padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Rounded.WaterDrop, contentDescription = null, tint = Danger)
                Spacer(Modifier.width(8.dp))
                Text(alarm, color = Danger, fontWeight = FontWeight.Bold)
            }
        }
    }

    // Résumé maison : chips cliquables.
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
        StatChip(
            icon = Icons.Rounded.Lightbulb,
            value = "${stats.lightsOn}",
            label = if (stats.lightsOn <= 1) "allumée" else "allumées",
            tint = if (stats.lightsOn > 0) Gold else Soft,
            modifier = Modifier.weight(1f),
            onClick = if (enabled) ({ confirm = "lights" }) else null
        )
        StatChip(
            icon = Icons.Rounded.Blinds,
            value = "${stats.coversOpen}/${stats.coversTotal}",
            label = "volets ouverts",
            tint = if (stats.coversOpen > 0) OnSurface else Soft,
            modifier = Modifier.weight(1f),
            onClick = if (enabled && stats.coversTotal > 0) ({ confirm = "covers" }) else null
        )
        StatChip(
            icon = Icons.Rounded.Thermostat,
            value = stats.tempAvg?.let { DeviceProfile.formatTemperatureC(it) + "°" } ?: "—",
            label = if (stats.tempMin != null && stats.tempMax != null)
                "${DeviceProfile.formatTemperatureC(stats.tempMin)}–${DeviceProfile.formatTemperatureC(stats.tempMax)}°" else "moyenne",
            tint = Mint,
            modifier = Modifier.weight(1f),
            onClick = null
        )
    }
    if (stats.offline > 0 || stats.batteryLow > 0) {
        Surface(onClick = onHealth, color = SurfaceHigh, shape = RoundedCornerShape(14.dp), modifier = Modifier.fillMaxWidth()) {
            Row(Modifier.padding(12.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                if (stats.offline > 0) {
                    Icon(Icons.Rounded.WifiOff, contentDescription = null, tint = Danger, modifier = Modifier.size(20.dp))
                    Text("${stats.offline} hors ligne", color = Danger)
                }
                if (stats.batteryLow > 0) {
                    Icon(Icons.Rounded.BatteryAlert, contentDescription = null, tint = Gold, modifier = Modifier.size(20.dp))
                    Text("${stats.batteryLow} pile(s) faible(s)", color = Gold)
                }
                Spacer(Modifier.weight(1f))
                Icon(Icons.Rounded.ChevronRight, contentDescription = "Voir la santé", tint = Soft)
            }
        }
    }

    if (pinned.isNotEmpty()) {
        LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
            items(pinned, key = { it.id }) { scenario ->
                Surface(
                    onClick = { onRunScenario(scenario) },
                    enabled = enabled,
                    shape = RoundedCornerShape(999.dp),
                    color = SurfaceHigh
                ) {
                    Row(Modifier.padding(horizontal = 14.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                        Icon(Icons.Rounded.AutoAwesome, contentDescription = null, tint = Gold, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(6.dp))
                        Text(scenario.data.optString("name", "Scénario"), fontWeight = FontWeight.SemiBold)
                    }
                }
            }
        }
    }

    if (rooms.isEmpty()) Tile {
        Text("Aucun appareil pour le moment.", color = Soft)
        Text("Associez un appareil Zigbee depuis Plus, puis placez-le sur le plan.", color = Soft)
    }

    rooms.forEach { room ->
        Surface(color = SurfaceColor, shape = RoundedCornerShape(20.dp), modifier = Modifier.fillMaxWidth()) {
            Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Surface(onClick = { onRoom(room.roomId) }, color = Color.Transparent, shape = RoundedCornerShape(12.dp)) {
                    Row(Modifier.padding(start = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Text(room.name, fontSize = 18.sp, fontWeight = FontWeight.Bold)
                                if (room.occupied) {
                                    Spacer(Modifier.width(6.dp))
                                    Icon(Icons.Rounded.DirectionsWalk, contentDescription = "Présence", tint = Mint, modifier = Modifier.size(18.dp))
                                }
                                climateLabel(room)?.let {
                                    Spacer(Modifier.width(10.dp))
                                    Text(it, color = Mint, fontSize = 14.sp, fontWeight = FontWeight.Medium)
                                }
                            }
                            Text(roomCountsLabel(room), color = Soft, fontSize = 12.sp)
                        }
                        RoomLightButton(room, enabled, controller)
                        Icon(Icons.Rounded.ChevronRight, contentDescription = "Ouvrir ${room.name}", tint = Soft)
                    }
                }
                room.favorites.chunked(2).forEach { row ->
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                        row.forEach { profile ->
                            Box(Modifier.weight(1f)) {
                                DeviceCard(
                                    profile = profile,
                                    pending = profile.device.id in state.pending,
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
    }

    when (confirm) {
        "lights" -> AlertDialog(
            onDismissRequest = { confirm = null },
            title = { Text("Lumières de la maison") },
            text = { Text(if (stats.lightsOn > 0) "${stats.lightsOn} lumière(s) allumée(s)." else "Toutes les lumières sont éteintes.") },
            confirmButton = {
                TextButton(onClick = { controller.setRoomLights(null, "OFF"); confirm = null }, enabled = stats.lightsOn > 0) { Text("Tout éteindre") }
            },
            dismissButton = { TextButton(onClick = { confirm = null }) { Text("Annuler") } }
        )
        "covers" -> AlertDialog(
            onDismissRequest = { confirm = null },
            title = { Text("Volets de la maison") },
            text = { Text("${stats.coversOpen} ouvert(s) sur ${stats.coversTotal}.") },
            confirmButton = {
                TextButton(onClick = { controller.setRoomCovers(null, "CLOSE"); confirm = null }) { Text("Tout fermer") }
            },
            dismissButton = {
                TextButton(onClick = { controller.setRoomCovers(null, "OPEN"); confirm = null }) { Text("Tout ouvrir") }
            }
        )
    }
}

@Composable
private fun StatChip(
    icon: ImageVector,
    value: String,
    label: String,
    tint: Color,
    modifier: Modifier,
    onClick: (() -> Unit)?
) {
    val content: @Composable () -> Unit = {
        Column(Modifier.padding(horizontal = 12.dp, vertical = 10.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(icon, contentDescription = null, tint = tint, modifier = Modifier.size(20.dp))
                Spacer(Modifier.width(6.dp))
                Text(value, fontSize = 20.sp, fontWeight = FontWeight.Bold, color = tint)
            }
            Text(label, color = Soft, fontSize = 12.sp, maxLines = 1)
        }
    }
    if (onClick != null) Surface(onClick = onClick, color = SurfaceHigh, shape = RoundedCornerShape(16.dp), modifier = modifier) { content() }
    else Surface(color = SurfaceHigh, shape = RoundedCornerShape(16.dp), modifier = modifier) { content() }
}
