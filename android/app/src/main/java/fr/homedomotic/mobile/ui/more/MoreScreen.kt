package fr.homedomotic.mobile.ui.more

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Backup
import androidx.compose.material.icons.rounded.Bolt
import androidx.compose.material.icons.rounded.ChevronRight
import androidx.compose.material.icons.rounded.Code
import androidx.compose.material.icons.rounded.Devices
import androidx.compose.material.icons.rounded.HealthAndSafety
import androidx.compose.material.icons.rounded.History
import androidx.compose.material.icons.rounded.Bedtime
import androidx.compose.material.icons.rounded.Map
import androidx.compose.material.icons.rounded.ShowChart
import androidx.compose.material3.Icon
import androidx.compose.material3.Surface
import androidx.compose.ui.Alignment
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.unit.dp
import fr.homedomotic.mobile.HomeModes
import fr.homedomotic.mobile.ui.mode.modeColor
import fr.homedomotic.mobile.ui.mode.modeIcon
import fr.homedomotic.mobile.ui.theme.SurfaceHigh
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
import fr.homedomotic.mobile.ui.login.LoginScreen
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft

private data class MoreEntry(val page: String, val icon: ImageVector, val title: String, val subtitle: String)

private val moreEntries = listOf(
    MoreEntry("night", Icons.Rounded.Bedtime, "Mode nuit", "Heures et délai de la fin automatique"),
    MoreEntry("equipments", Icons.Rounded.Devices, "Équipements", "Tous les appareils, recherche, favoris"),
    MoreEntry("plan", Icons.Rounded.Map, "Plan", "Pièces dessinées et placement des appareils"),
    MoreEntry("energy", Icons.Rounded.Bolt, "Énergie", "Tempo, Linky, coût et prises"),
    MoreEntry("metrics", Icons.Rounded.ShowChart, "Mesures", "Courbes température / humidité"),
    MoreEntry("activity", Icons.Rounded.History, "Activité", "Exécutions et journal « pourquoi » (Pi)"),
    MoreEntry("health", Icons.Rounded.HealthAndSafety, "Santé Zigbee", "Appareils hors ligne, pièce courante (Pi)"),
    MoreEntry("backup", Icons.Rounded.Backup, "Sauvegarde", "Exporter ou restaurer la configuration (Pi)"),
)

@Composable
fun MoreScreen(
    state: MobileState,
    controller: MobileController,
    advanced: () -> Unit,
    onMode: () -> Unit,
    onPage: (String) -> Unit,
) {
    Heading("Plus", "Réglages, outils et compte")
    val mode = HomeModes.current(state.config)
    MoreRow(modeIcon(mode), "Mode de la maison", "${HomeModes.label(mode)} · exceptions de journée", modeColor(mode), onMode)
    moreEntries.forEach { entry ->
        val subtitle = if (entry.page == "health") state.healthSummary ?: entry.subtitle else entry.subtitle
        MoreRow(entry.icon, entry.title, subtitle, Gold) { onPage(entry.page) }
    }
    MoreRow(Icons.Rounded.Code, "Outils avancés", "Éditeur JSON, scénarios guidés complets", Soft, advanced)
    DeviceJoinCard(state, controller)
    Tile {
        Text("Raccourcis", fontSize = 17.sp, fontWeight = FontWeight.SemiBold)
        Text(
            "Widget « HomeDomotic » (mode + scénarios épinglés), tuile Réglages rapides « Lumières maison » " +
                "et appui long sur l’icône de l’app pour vos scénarios épinglés.",
            color = Soft, fontSize = 14.sp
        )
    }
    Tile {
        Text("Connexion", fontSize = 17.sp, fontWeight = FontWeight.SemiBold)
        Text("Source actuelle : ${state.source}", color = Soft)
        Text("Le Pi local est utilisé en priorité lorsqu’il est joignable.", color = Soft, fontSize = 13.sp)
        if (controller.hasRemoteSession()) OutlinedButton(onClick = controller::signOut) { Text("Déconnecter Supabase") }
    }
    if (state.source == "Hors ligne" && !controller.hasRemoteSession()) LoginScreen(controller)
}

@Composable
private fun MoreRow(icon: ImageVector, title: String, subtitle: String, tint: Color, onClick: () -> Unit) {
    Surface(onClick = onClick, color = SurfaceHigh, shape = RoundedCornerShape(16.dp), modifier = Modifier.fillMaxWidth()) {
        Row(Modifier.padding(horizontal = 14.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(icon, contentDescription = null, tint = tint, modifier = Modifier.size(26.dp))
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f)) {
                Text(title, fontWeight = FontWeight.SemiBold, fontSize = 16.sp)
                Text(subtitle, color = Soft, fontSize = 13.sp)
            }
            Icon(Icons.Rounded.ChevronRight, contentDescription = null, tint = Soft)
        }
    }
}

@Composable
fun DeviceJoinCard(state: MobileState, controller: MobileController) {
    Tile {
        Text("Ajouter un appareil", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text(
            "Mettez votre appareil Zigbee en mode association selon sa notice. Un appareil lié à une autre passerelle doit parfois être réinitialisé.",
            color = Soft
        )
        if (state.source == "Pi local") {
            if (state.joinRemaining > 0) {
                Text("Association ouverte · ${state.joinRemaining} s restantes", color = Gold)
                OutlinedButton(onClick = controller::dismissJoin) { Text("Masquer le suivi") }
            } else {
                Button(onClick = controller::openJoin, modifier = Modifier.fillMaxWidth()) {
                    Text("Ouvrir l’association · 60 s")
                }
            }
        } else Text("Rejoignez le Wi-Fi du foyer pour associer un appareil au Pi.", color = Gold)
    }
}
