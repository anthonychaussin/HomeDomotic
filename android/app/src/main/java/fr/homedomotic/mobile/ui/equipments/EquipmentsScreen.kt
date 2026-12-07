package fr.homedomotic.mobile.ui.equipments

import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.device.stateJson
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft

@Composable
fun EquipmentsScreen(
    state: MobileState,
    controller: MobileController,
    onOpen: (String) -> Unit,
) {
    var filter by remember { mutableStateOf("all") }
    var query by remember { mutableStateOf("") }
    val assignments = state.config.filter { it.kind == "assignment" && !it.deleted }
    val rooms = state.config.filter { it.kind == "room" && !it.deleted }
    val devices = state.devices.filter { d ->
        val role = assignments.firstOrNull { it.data.optString("deviceId") == d.id }?.data?.optString("role").orEmpty()
        if (role == "remote") return@filter false
        val s = d.stateJson()
        val type = when {
            role == "light" || s.has("brightness") -> "light"
            role == "shutter" || s.has("position") -> "cover"
            role == "plug" || s.has("power") || s.has("energy") -> "plug"
            s.has("occupancy") || s.has("presence") -> "presence"
            s.has("contact") -> "opening"
            s.has("temperature") || s.has("humidity") -> "sensor"
            role == "heater" -> "thermostat"
            else -> "other"
        }
        if (filter != "all" && type != filter) return@filter false
        query.isBlank() || d.name.contains(query, ignoreCase = true)
    }.sortedBy { it.name }

    Heading("Équipements", "Tous les appareils · étoile = favori Accueil")
    Tile {
        androidx.compose.material3.OutlinedTextField(
            value = query,
            onValueChange = { query = it },
            label = { Text("Rechercher") },
            modifier = Modifier.fillMaxWidth()
        )
        androidx.compose.foundation.layout.Row(
            horizontalArrangement = androidx.compose.foundation.layout.Arrangement.spacedBy(6.dp),
            modifier = Modifier.padding(top = 8.dp)
        ) {
            listOf(
                "all" to "Tous",
                "light" to "Lumières",
                "plug" to "Prises",
                "cover" to "Volets",
                "sensor" to "Capteurs",
                "presence" to "Présence",
                "opening" to "Ouvertures"
            ).forEach { (id, label) ->
                androidx.compose.material3.FilterChip(
                    selected = filter == id,
                    onClick = { filter = id },
                    label = { Text(label) }
                )
            }
        }
    }
    devices.forEach { device ->
        val starred = device.id in state.favorites
        val roomName = assignments.firstOrNull { it.data.optString("deviceId") == device.id }
            ?.data?.optString("roomId")
            ?.let { id -> rooms.firstOrNull { it.id == id }?.data?.optString("name") }
        Tile {
            Text(device.name, fontWeight = FontWeight.SemiBold, color = Gold)
            if (!roomName.isNullOrBlank()) Text(roomName, color = Soft, fontSize = 13.sp)
            androidx.compose.foundation.layout.Row {
                TextButton(onClick = { onOpen(device.id) }) { Text("Détail") }
                OutlinedButton(onClick = { controller.toggleFavorite(device.id) }) {
                    Text(if (starred) "★ Favori" else "☆ Favori")
                }
            }
        }
    }
    if (devices.isEmpty()) Tile { Text("Aucun équipement pour ce filtre.", color = Soft) }
}
