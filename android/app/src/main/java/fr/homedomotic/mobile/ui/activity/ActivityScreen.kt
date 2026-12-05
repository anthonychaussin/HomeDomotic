package fr.homedomotic.mobile.ui.activity

import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Soft

@Composable
fun ActivityScreen(state: MobileState, controller: MobileController) {
    LaunchedEffect(Unit) {
        if (state.source == "Pi local" && state.activityLines.isEmpty()) controller.loadActivity()
    }
    Heading("Activité", "Timeline des scénarios et journal « pourquoi »")
    Tile {
        Text("Exécutions", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text("Horaires en Europe/Berlin, noms des scénarios quand connus.", color = Soft, fontSize = 13.sp)
        OutlinedButton(
            onClick = { controller.loadActivity() },
            modifier = Modifier.fillMaxWidth(),
            enabled = state.source == "Pi local"
        ) { Text("Actualiser") }
        if (state.source != "Pi local") {
            Text("Disponible uniquement sur le Wi-Fi du foyer (Pi local).", color = Soft)
        } else if (state.activityLines.isEmpty()) {
            Text("Aucune exécution chargée pour l’instant.", color = Soft)
        } else {
            state.activityLines.forEach { Text(it, color = Soft, fontSize = 13.sp) }
        }
    }
}
