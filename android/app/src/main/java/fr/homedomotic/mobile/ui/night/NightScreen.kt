package fr.homedomotic.mobile.ui.night

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.OutlinedTextField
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
import fr.homedomotic.mobile.WakeUpSettings
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun NightScreen(state: MobileState, controller: MobileController) {
    val saved = WakeUpSettings.of(state.config)
    var draft by remember(saved) { mutableStateOf(saved) }
    val error = draft.error()

    Heading("Mode nuit", "Quand la maison considère que vous êtes levé")
    Tile {
        Text(
            "Le mode nuit s’arrête quand un volet s’ouvre ou que quelqu’un bouge hors de la chambre, dans cette plage horaire.",
            color = Soft, fontSize = 14.sp
        )
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
            OutlinedTextField(draft.from, { draft = draft.copy(from = it.trim()) }, label = { Text("À partir de") },
                singleLine = true, modifier = Modifier.weight(1f))
            OutlinedTextField(draft.to, { draft = draft.copy(to = it.trim()) }, label = { Text("Jusqu’à") },
                singleLine = true, modifier = Modifier.weight(1f))
        }
        Text("Délai après « Bonne nuit »", fontWeight = FontWeight.Medium)
        Text("Pendant ce temps, vos allées et venues ne comptent pas comme un réveil.", color = Soft, fontSize = 13.sp)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            (WakeUpSettings.delays + saved.minNightMinutes).distinct().sorted().forEach { minutes ->
                FilterChip(
                    selected = draft.minNightMinutes == minutes,
                    onClick = { draft = draft.copy(minNightMinutes = minutes) },
                    label = { Text(WakeUpSettings.delayLabel(minutes)) }
                )
            }
        }
        error?.let { Text(it, color = Gold, fontSize = 13.sp) }
        Button(onClick = { controller.saveWakeUp(draft) }, enabled = error == null && draft != saved,
            modifier = Modifier.fillMaxWidth()) { Text("Enregistrer") }
        TextButton(onClick = { draft = WakeUpSettings() }, modifier = Modifier.fillMaxWidth()) {
            Text("Remettre les valeurs d’origine")
        }
    }
}
