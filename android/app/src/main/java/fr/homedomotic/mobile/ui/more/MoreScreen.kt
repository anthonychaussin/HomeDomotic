package fr.homedomotic.mobile.ui.more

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
import fr.homedomotic.mobile.ui.login.LoginScreen
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft

@Composable
fun MoreScreen(
    state: MobileState,
    controller: MobileController,
    advanced: () -> Unit,
    onMetrics: () -> Unit,
    onEnergy: () -> Unit,
    onActivity: () -> Unit,
    onHealth: () -> Unit,
    onBackup: () -> Unit,
    onEquipments: () -> Unit = {},
) {
    Heading("Plus", "Association, mesures et compte")
    DeviceJoinCard(state, controller)
    Tile {
        Text("Équipements", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text("Tous les appareils, filtres et favoris Accueil.", color = Soft)
        OutlinedButton(onClick = onEquipments, modifier = Modifier.fillMaxWidth()) { Text("Ouvrir les équipements") }
    }
    Tile {
        Text("Énergie", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text("Index Tempo Linky, couleur du jour et coût estimé.", color = Soft)
        OutlinedButton(onClick = onEnergy, modifier = Modifier.fillMaxWidth()) { Text("Ouvrir l’énergie") }
    }
    Tile {
        Text("Activité", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text("Timeline des scénarios et journal « pourquoi ».", color = Soft)
        OutlinedButton(onClick = onActivity, modifier = Modifier.fillMaxWidth()) { Text("Ouvrir l’activité") }
    }
    Tile {
        Text("Santé Zigbee", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text(state.healthSummary ?: "Appareils hors ligne regroupés.", color = Soft)
        OutlinedButton(onClick = onHealth, modifier = Modifier.fillMaxWidth()) { Text("Ouvrir la santé") }
    }
    Tile {
        Text("Sauvegarde", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text("Exporter ou restaurer la configuration du Pi.", color = Soft)
        OutlinedButton(onClick = onBackup, modifier = Modifier.fillMaxWidth()) { Text("Ouvrir la sauvegarde") }
    }
    Tile {
        Text("Mesures", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text("Courbes horaires de température et d’humidité.", color = Soft)
        OutlinedButton(onClick = onMetrics, modifier = Modifier.fillMaxWidth()) { Text("Ouvrir les mesures") }
    }
    Tile {
        Text("Outils avancés", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text("Éditeur JSON et scénarios guidés complets.", color = Soft)
        Button(onClick = advanced, modifier = Modifier.fillMaxWidth()) { Text("Ouvrir les outils avancés") }
    }
    Tile {
        Text("Foyer", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text(
            "Les comptes Supabase du même foyer partagent appareils et commandes (RLS). L’invitation par lien arrivera plus tard.",
            color = Soft
        )
        Text("Aperçu U6 — pas d’envoi d’invitation dans cette version.", color = Soft, fontSize = 13.sp)
    }
    Tile {
        Text("Widgets & raccourcis", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text(
            "Un widget Accueil stub et des raccourcis de scènes sont déclarés ; le pin sur l’écran d’accueil viendra ensuite.",
            color = Soft
        )
        Text("Aperçu U7.", color = Soft, fontSize = 13.sp)
    }
    Tile {
        Text("Connexion", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        Text("Source actuelle : ${state.source}", color = Soft)
        Text("Le Pi local est utilisé en priorité lorsqu’il est joignable.", color = Soft)
        if (controller.hasRemoteSession()) OutlinedButton(onClick = controller::signOut) { Text("Déconnecter Supabase") }
    }
    if (state.source == "Hors ligne" && !controller.hasRemoteSession()) LoginScreen(controller)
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
