package fr.homedomotic.mobile.ui.plan

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.ConfigDocument
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.R
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft

private fun roomPoints(room: ConfigDocument): List<Pair<Float, Float>> {
    val polygon = room.data.optJSONArray("polygon") ?: return emptyList()
    return (0 until polygon.length()).mapNotNull { i ->
        runCatching {
            val p = polygon.getJSONArray(i)
            p.getDouble(0).toFloat() to p.getDouble(1).toFloat()
        }.getOrNull()
    }
}

private fun insideRoom(x: Float, y: Float, points: List<Pair<Float, Float>>): Boolean {
    var inside = false
    for (i in points.indices) {
        val j = if (i == 0) points.lastIndex else i - 1
        val (xi, yi) = points[i]
        val (xj, yj) = points[j]
        if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside
    }
    return inside
}

@Composable
fun PlanScreen(state: MobileState, controller: MobileController) {
    val rooms = state.config.filter { it.kind == "room" && !it.deleted }
    val assignments = state.config.filter { it.kind == "assignment" && !it.deleted }
    val missingRooms = setOf("Salle de bains", "Chambre", "Entrée", "Séjour-cuisine", "Terrasse") -
        rooms.map { it.data.optString("name") }.toSet()
    var selectedDeviceId by remember { mutableStateOf<String?>(null) }
    var selectedRoomId by remember { mutableStateOf<String?>(null) }
    var role by remember { mutableStateOf("light") }
    Heading("Ma maison", "Votre appartement, ses pièces et ses équipements")
    Tile {
        Text("Plan de l’appartement", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Box(
            Modifier
                .fillMaxWidth()
                .aspectRatio(100f / 80.2f)
                .background(Color(0xFFFFFAF7), RoundedCornerShape(12.dp))
        ) {
            Image(
                painterResource(R.drawable.apartment_trace),
                contentDescription = "Plan redessiné de l’appartement",
                modifier = Modifier.fillMaxSize(),
                contentScale = ContentScale.FillBounds
            )
            Canvas(
                Modifier
                    .fillMaxSize()
                    .pointerInput(rooms, selectedDeviceId, selectedRoomId, role) {
                        detectTapGestures { point ->
                            val device = state.devices.firstOrNull { it.id == selectedDeviceId } ?: return@detectTapGestures
                            val x = (point.x / size.width * 100f).coerceIn(0f, 100f)
                            val y = (point.y / size.height * 80.2f).coerceIn(0f, 80.2f)
                            val room = rooms.firstOrNull { insideRoom(x, y, roomPoints(it)) }
                                ?: rooms.firstOrNull { it.id == selectedRoomId }
                            if (room != null) {
                                controller.placeDevice(device, role, room.id, x.toDouble(), y.toDouble())
                                selectedDeviceId = null
                            }
                        }
                    }
            ) {
                rooms.forEach { room ->
                    val points = roomPoints(room)
                    if (points.size >= 3) {
                        val path = Path().apply {
                            moveTo(points[0].first / 100f * size.width, points[0].second / 80.2f * size.height)
                            points.drop(1).forEach { (x, y) -> lineTo(x / 100f * size.width, y / 80.2f * size.height) }
                            close()
                        }
                        drawPath(path, Gold.copy(alpha = 0.09f))
                        drawPath(path, Gold.copy(alpha = 0.65f), style = Stroke(width = 1.5.dp.toPx()))
                    }
                }
                assignments.forEach { item ->
                    val position = item.data.optJSONArray("position") ?: return@forEach
                    val x = position.optDouble(0, -1.0).toFloat()
                    val y = position.optDouble(1, -1.0).toFloat()
                    if (x in 0f..100f && y in 0f..80.2f) {
                        val center = Offset(x / 100f * size.width, y / 80.2f * size.height)
                        drawCircle(Color(0xFF713145), radius = 10.dp.toPx(), center = center)
                        drawCircle(Color.White, radius = 10.dp.toPx(), center = center, style = Stroke(2.dp.toPx()))
                    }
                }
            }
        }
        if (missingRooms.isNotEmpty()) {
            Text("Le plan est visible. Ajoutez les pièces manquantes pour y placer des appareils.", color = Soft)
            Button(onClick = controller::importRooms, modifier = Modifier.fillMaxWidth()) {
                Text("Créer ${missingRooms.size} pièce${if (missingRooms.size > 1) "s" else ""} du plan")
            }
        }
    }
    if (rooms.isNotEmpty()) Tile {
        Text("Placer un appareil", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text("Choisissez un appareil et touchez son emplacement sur le plan.", color = Soft)
        SelectionMenu("Appareil", state.devices, selectedDeviceId, { it.name }, { it.id }) { selectedDeviceId = it }
        SelectionMenu(
            "Type",
            fr.homedomotic.mobile.device.DeviceRoles.options,
            role,
            fr.homedomotic.mobile.device.DeviceRoles::label,
            { it }
        ) { role = it }
        SelectionMenu("Pièce si le point est hors contour", rooms, selectedRoomId, { it.data.optString("name") }, { it.id }) {
            selectedRoomId = it
        }
        if (selectedDeviceId != null) Text("Touchez maintenant le plan pour placer ou déplacer l’appareil.", color = Gold)
    }
    if (assignments.isNotEmpty()) Tile {
        Text("Sur le plan", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        assignments.forEach { item ->
            val device = state.devices.firstOrNull { it.id == item.data.optString("deviceId") }
            val room = rooms.firstOrNull { it.id == item.data.optString("roomId") }
            Text("${device?.name ?: "Appareil inconnu"} · ${room?.data?.optString("name") ?: "Sans pièce"}", color = Soft)
        }
    }
}

@Composable
fun <T> SelectionMenu(
    title: String,
    items: List<T>,
    selected: String?,
    label: (T) -> String,
    id: (T) -> String,
    onSelected: (String) -> Unit
) {
    var expanded by remember { mutableStateOf(false) }
    Column {
        Text(title, color = Soft, fontSize = 13.sp)
        Box {
            OutlinedButton(onClick = { expanded = true }, modifier = Modifier.fillMaxWidth()) {
                Text(items.firstOrNull { id(it) == selected }?.let(label) ?: "Choisir")
            }
            DropdownMenu(expanded = expanded, onDismissRequest = { expanded = false }) {
                items.forEach { item ->
                    DropdownMenuItem(text = { Text(label(item)) }, onClick = {
                        onSelected(id(item)); expanded = false
                    })
                }
            }
        }
    }
}
