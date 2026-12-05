package fr.homedomotic.mobile.ui.backup

import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Button
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Soft

@Composable
fun BackupScreen(state: MobileState, controller: MobileController) {
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri: Uri? ->
        if (uri != null) controller.restoreBackup(uri)
    }
    Heading("Sauvegarde", "Export / restauration de la configuration locale")
    Tile {
        Text("Configuration", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text(
            "Scénarios, pièces, affectations et réglages du Pi. Les volumes Docker et le coordinateur Zigbee restent hors de ce fichier.",
            color = Soft, fontSize = 13.sp
        )
        Button(
            onClick = { controller.exportBackup() },
            modifier = Modifier.fillMaxWidth(),
            enabled = state.source == "Pi local"
        ) { Text("Exporter vers Téléchargements") }
        OutlinedButton(
            onClick = { pick.launch(arrayOf("application/json", "text/*", "*/*")) },
            modifier = Modifier.fillMaxWidth(),
            enabled = state.source == "Pi local"
        ) { Text("Restaurer depuis un fichier") }
        if (state.source != "Pi local") {
            Text("Disponible uniquement sur le Wi-Fi du foyer (Pi local).", color = Soft)
        }
        state.backupStatus?.let { Text(it, color = Soft, fontSize = 13.sp) }
    }
}
