package fr.homedomotic.mobile.ui.health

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
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Mint
import fr.homedomotic.mobile.ui.theme.Soft

@Composable
fun HealthScreen(state: MobileState, controller: MobileController) {
    LaunchedEffect(Unit) {
        if (state.source == "Pi local" && state.healthSummary == null) controller.loadHealth()
    }
    Heading("Santé Zigbee", "Appareils hors ligne et pièce courante")
    Tile {
        Text("Où es-tu ?", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text(
            state.healthLocation ?: "Tirez pour actualiser (Pi local).",
            color = Mint,
            fontSize = 15.sp
        )
    }
    Tile {
        Text("Réseau", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        OutlinedButton(
            onClick = { controller.loadHealth() },
            modifier = Modifier.fillMaxWidth(),
            enabled = state.source == "Pi local"
        ) { Text("Vérifier") }
        if (state.source != "Pi local") {
            Text("Disponible uniquement sur le Wi-Fi du foyer (Pi local).", color = Soft)
        } else {
            val summary = state.healthSummary ?: "Chargez pour voir l’état."
            val ok = state.healthOffline.isEmpty() && state.healthSummary != null
            Text(summary, color = if (ok) Mint else if (state.healthOffline.isNotEmpty()) Danger else Soft)
            state.healthOffline.forEach { Text("• $it", color = Soft, fontSize = 13.sp) }
        }
    }
}
