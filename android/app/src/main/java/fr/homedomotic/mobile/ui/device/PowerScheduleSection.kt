package fr.homedomotic.mobile.ui.device

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.ConfigDocument
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Soft
import org.json.JSONArray
import org.json.JSONObject

private val dayLabels = listOf(1 to "Lun", 2 to "Mar", 3 to "Mer", 4 to "Jeu", 5 to "Ven", 6 to "Sam", 7 to "Dim")

@Composable
fun PowerScheduleSection(
    deviceId: String,
    existing: ConfigDocument?,
    enabledUi: Boolean,
    onSave: (id: String?, data: JSONObject) -> Unit
) {
    var enabled by remember(existing?.id, existing?.editedAt) {
        mutableStateOf(existing?.data?.optBoolean("enabled", true) != false)
    }
    var windows by remember(existing?.id, existing?.editedAt) {
        mutableStateOf(parseWindows(existing?.data))
    }

    Tile {
        Text("Période d’allumage", fontWeight = FontWeight.SemiBold)
        Text("Allume dans ces plages (heure locale). Hors plage : éteint.", color = Soft, fontSize = 13.sp)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            FilterChip(selected = enabled, onClick = { enabled = true }, label = { Text("Activé") }, enabled = enabledUi)
            FilterChip(selected = !enabled, onClick = { enabled = false }, label = { Text("Désactivé") }, enabled = enabledUi)
        }
        windows.forEachIndexed { index, win ->
            Column(verticalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                Text("Plage ${index + 1}", fontWeight = FontWeight.Medium)
                Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                    dayLabels.forEach { (day, label) ->
                        val on = day in win.days
                        FilterChip(
                            selected = on,
                            onClick = {
                                windows = windows.toMutableList().also { list ->
                                    val days = if (on) win.days - day else win.days + day
                                    list[index] = win.copy(days = days.sorted())
                                }
                            },
                            label = { Text(label) },
                            enabled = enabledUi
                        )
                    }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                    OutlinedTextField(
                        value = win.start,
                        onValueChange = { v ->
                            windows = windows.toMutableList().also { it[index] = win.copy(start = v) }
                        },
                        label = { Text("Début HH:mm") },
                        modifier = Modifier.weight(1f),
                        enabled = enabledUi
                    )
                    OutlinedTextField(
                        value = win.end,
                        onValueChange = { v ->
                            windows = windows.toMutableList().also { it[index] = win.copy(end = v) }
                        },
                        label = { Text("Fin HH:mm") },
                        modifier = Modifier.weight(1f),
                        enabled = enabledUi
                    )
                }
                if (windows.size > 1) {
                    OutlinedButton(onClick = { windows = windows.filterIndexed { i, _ -> i != index } }, enabled = enabledUi) {
                        Text("Retirer cette plage")
                    }
                }
            }
        }
        OutlinedButton(
            onClick = { windows = windows + ScheduleWin(listOf(1, 2, 3, 4, 5, 6, 7), "08:00", "22:00") },
            enabled = enabledUi,
            modifier = Modifier.fillMaxWidth()
        ) { Text("Ajouter une plage") }
        Button(
            onClick = {
                val data = JSONObject()
                    .put("deviceId", deviceId)
                    .put("enabled", enabled)
                    .put("windows", JSONArray().also { arr ->
                        windows.forEach { w ->
                            arr.put(
                                JSONObject()
                                    .put("days", JSONArray(w.days))
                                    .put("start", w.start)
                                    .put("end", w.end)
                                    .put("enabled", true)
                            )
                        }
                    })
                onSave(existing?.id, data)
            },
            enabled = enabledUi && windows.isNotEmpty() && windows.all { it.days.isNotEmpty() },
            modifier = Modifier.fillMaxWidth()
        ) { Text("Enregistrer le planning") }
    }
}

private data class ScheduleWin(val days: List<Int>, val start: String, val end: String)

private fun parseWindows(data: JSONObject?): List<ScheduleWin> {
    val arr = data?.optJSONArray("windows") ?: return listOf(ScheduleWin(listOf(1, 2, 3, 4, 5, 6, 7), "14:00", "22:00"))
    if (arr.length() == 0) return listOf(ScheduleWin(listOf(1, 2, 3, 4, 5, 6, 7), "08:00", "22:00"))
    return (0 until arr.length()).map { i ->
        val w = arr.getJSONObject(i)
        val daysArr = w.optJSONArray("days")
        val days = if (daysArr == null) listOf(1, 2, 3, 4, 5, 6, 7)
        else (0 until daysArr.length()).map { daysArr.getInt(it) }
        ScheduleWin(days, w.optString("start", "08:00"), w.optString("end", "22:00"))
    }
}
