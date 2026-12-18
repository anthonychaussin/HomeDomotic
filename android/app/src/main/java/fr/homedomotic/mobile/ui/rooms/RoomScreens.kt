package fr.homedomotic.mobile.ui.rooms

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.ChevronRight
import androidx.compose.material.icons.rounded.DirectionsWalk
import androidx.compose.material.icons.rounded.KeyboardArrowDown
import androidx.compose.material.icons.rounded.KeyboardArrowUp
import androidx.compose.material.icons.rounded.Lightbulb
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.device.observedSummary
import fr.homedomotic.mobile.device.pctToBrightness
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.device.deviceIcon
import fr.homedomotic.mobile.ui.device.isActive
import fr.homedomotic.mobile.ui.device.primaryAction
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Mint
import fr.homedomotic.mobile.ui.theme.OnSurface
import fr.homedomotic.mobile.ui.theme.Soft
import fr.homedomotic.mobile.ui.theme.SurfaceHigh

fun climateLabel(room: RoomView): String? {
    val parts = buildList {
        room.temperature?.let { add(DeviceProfile.formatTemperatureC(it) + " °C") }
        room.humidity?.let { add("${Math.round(it)} %") }
    }
    return parts.joinToString(" · ").ifBlank { null }
}

fun roomCountsLabel(room: RoomView): String = buildList {
    if (room.lights.isNotEmpty()) add(if (room.lightsOn == 0) "lumières éteintes" else "${room.lightsOn}/${room.lights.size} allumée(s)")
    if (room.covers.isNotEmpty()) add("${room.coversOpen}/${room.covers.size} volet(s) ouvert(s)")
    if (room.offline > 0) add("${room.offline} hors ligne")
}.joinToString(" · ").ifBlank { "${room.devices.size} appareil(s)" }

/** Bouton lumière de pièce : allumé si au moins une lumière ON ; tap = tout éteindre / tout allumer. */
@Composable
fun RoomLightButton(room: RoomView, enabled: Boolean, controller: MobileController) {
    if (room.lights.isEmpty() || room.roomId == null) return
    val on = room.lightsOn > 0
    Box(
        Modifier
            .size(44.dp)
            .clip(CircleShape)
            .background(if (on) Gold else Color(0xFF34404F))
            .clickable(enabled = enabled) { controller.setRoomLights(room.roomId, if (on) "OFF" else "ON") },
        contentAlignment = Alignment.Center
    ) {
        Icon(
            Icons.Rounded.Lightbulb,
            contentDescription = if (on) "Éteindre ${room.name}" else "Allumer ${room.name}",
            tint = if (on) Color(0xFF10151E) else Soft
        )
    }
}

@Composable
fun RoomsScreen(state: MobileState, controller: MobileController, onRoom: (String?) -> Unit) {
    val rooms = buildRooms(state)
    val enabled = state.source != "Hors ligne"
    Heading("Pièces", "Toute la maison, pièce par pièce")
    if (rooms.isEmpty()) Tile { Text("Aucune pièce. Créez-les depuis Plus › Plan.", color = Soft) }
    rooms.forEach { room ->
        Surface(
            onClick = { onRoom(room.roomId) },
            color = SurfaceHigh,
            shape = RoundedCornerShape(18.dp),
            modifier = Modifier.fillMaxWidth()
        ) {
            Row(Modifier.padding(14.dp), verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(room.name, fontSize = 18.sp, fontWeight = FontWeight.Bold)
                        if (room.occupied) {
                            Spacer(Modifier.width(6.dp))
                            Icon(Icons.Rounded.DirectionsWalk, contentDescription = "Présence", tint = Mint, modifier = Modifier.size(18.dp))
                        }
                    }
                    climateLabel(room)?.let { Text(it, color = OnSurface, fontSize = 15.sp, fontWeight = FontWeight.Medium) }
                    Text(roomCountsLabel(room), color = Soft, fontSize = 13.sp)
                }
                RoomLightButton(room, enabled, controller)
                Icon(Icons.Rounded.ChevronRight, contentDescription = null, tint = Soft)
            }
        }
    }
}

@Composable
fun RoomScreen(
    state: MobileState,
    controller: MobileController,
    roomId: String?,
    onOpenDevice: (String) -> Unit,
    onQuick: (DeviceProfile) -> Unit
) {
    val room = buildRooms(state).firstOrNull { it.roomId == roomId }
    if (room == null) {
        Tile { Text("Pièce introuvable ou vide.", color = Soft) }
        return
    }
    val enabled = state.source != "Hors ligne"
    Heading(room.name, listOfNotNull(climateLabel(room), roomCountsLabel(room)).joinToString(" · "))

    if (room.roomId != null && (room.lights.isNotEmpty() || room.covers.isNotEmpty())) {
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
            if (room.lights.isNotEmpty()) {
                FilledTonalButton(onClick = { controller.setRoomLights(room.roomId, "ON") }, enabled = enabled, modifier = Modifier.weight(1f)) { Text("Tout allumer") }
                FilledTonalButton(onClick = { controller.setRoomLights(room.roomId, "OFF") }, enabled = enabled, modifier = Modifier.weight(1f)) { Text("Tout éteindre") }
            }
        }
        if (room.covers.isNotEmpty()) Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
            FilledTonalButton(onClick = { controller.setRoomCovers(room.roomId, "OPEN") }, enabled = enabled, modifier = Modifier.weight(1f)) { Text("Ouvrir volets") }
            FilledTonalButton(onClick = { controller.setRoomCovers(room.roomId, "CLOSE") }, enabled = enabled, modifier = Modifier.weight(1f)) { Text("Fermer volets") }
        }
    }

    listOf(
        "Lumières" to room.lights,
        "Volets" to room.covers,
        "Prises" to room.switches,
        "Capteurs" to room.sensors,
        "Autres" to room.others
    ).filter { it.second.isNotEmpty() }.forEach { (title, items) ->
        Text(title, fontSize = 16.sp, fontWeight = FontWeight.SemiBold, color = Soft, modifier = Modifier.padding(top = 4.dp))
        items.forEach { profile ->
            DeviceRow(
                profile = profile,
                pending = profile.device.id in state.pending,
                enabled = enabled,
                controller = controller,
                onOpen = { onOpenDevice(profile.device.id) },
                onQuick = { onQuick(profile) }
            )
        }
    }
}

/** Ligne appareil avec contrôle direct (on/off, luminosité, volet ▲ ■ ▼). */
@Composable
fun DeviceRow(
    profile: DeviceProfile,
    pending: Boolean,
    enabled: Boolean,
    controller: MobileController,
    onOpen: () -> Unit,
    onQuick: () -> Unit
) {
    val offline = profile.device.availability == "offline"
    val canAct = enabled && !offline
    val active = !offline && profile.isActive()
    Surface(color = SurfaceHigh, shape = RoundedCornerShape(16.dp), modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(horizontal = 12.dp, vertical = 8.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(
                    Modifier
                        .size(42.dp)
                        .clip(CircleShape)
                        .background(if (active) profile.accentColor ?: Gold else Color(0xFF34404F))
                        .clickable(enabled = canAct) { if (!primaryAction(profile, controller)) onQuick() },
                    contentAlignment = Alignment.Center
                ) {
                    Icon(deviceIcon(profile), contentDescription = null, tint = if (active) Color(0xFF10151E) else Soft)
                    if (pending) CircularProgressIndicator(Modifier.size(42.dp), strokeWidth = 2.5.dp, color = Gold)
                }
                Spacer(Modifier.width(10.dp))
                Column(Modifier.weight(1f).clickable(onClick = onOpen)) {
                    Text(profile.device.name, fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(
                        when {
                            pending -> "Envoi…"
                            offline -> "Hors ligne"
                            else -> profile.observedSummary()
                        },
                        color = when { pending -> Gold; offline -> Danger; else -> Soft },
                        fontSize = 13.sp, maxLines = 2, overflow = TextOverflow.Ellipsis
                    )
                }
                when (profile) {
                    is DeviceProfile.Light -> if (profile.canPower) Switch(
                        checked = profile.powerOn == true,
                        onCheckedChange = { controller.send(profile.device, "state", if (it) "ON" else "OFF") },
                        enabled = canAct
                    )
                    is DeviceProfile.Switch -> Switch(
                        checked = profile.powerOn == true,
                        onCheckedChange = { controller.send(profile.device, "state", if (it) "ON" else "OFF") },
                        enabled = canAct
                    )
                    is DeviceProfile.Cover -> if (profile.canState) Row {
                        IconButton(onClick = { controller.send(profile.device, "state", "OPEN") }, enabled = canAct) {
                            Icon(Icons.Rounded.KeyboardArrowUp, contentDescription = "Ouvrir ${profile.device.name}")
                        }
                        IconButton(onClick = { controller.send(profile.device, "state", "STOP") }, enabled = canAct) {
                            Icon(Icons.Rounded.Stop, contentDescription = "Stop ${profile.device.name}")
                        }
                        IconButton(onClick = { controller.send(profile.device, "state", "CLOSE") }, enabled = canAct) {
                            Icon(Icons.Rounded.KeyboardArrowDown, contentDescription = "Fermer ${profile.device.name}")
                        }
                    }
                    else -> IconButton(onClick = onOpen) { Icon(Icons.Rounded.ChevronRight, contentDescription = "Détails", tint = Soft) }
                }
            }
            if (profile is DeviceProfile.Light && profile.canBrightness && profile.powerOn == true && !offline) {
                var pct by remember(profile.device.id, profile.brightnessPct) { mutableFloatStateOf((profile.brightnessPct ?: 80).toFloat()) }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Slider(
                        value = pct,
                        onValueChange = { pct = it },
                        onValueChangeFinished = { controller.send(profile.device, "brightness", pctToBrightness(pct.toInt())) },
                        valueRange = 1f..100f,
                        enabled = canAct,
                        modifier = Modifier.weight(1f)
                    )
                    Text("${pct.toInt()} %", color = Gold, fontSize = 13.sp, modifier = Modifier.padding(start = 8.dp).width(44.dp))
                }
            }
        }
    }
}
