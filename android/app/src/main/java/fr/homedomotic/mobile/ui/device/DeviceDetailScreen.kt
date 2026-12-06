package fr.homedomotic.mobile.ui.device

import fr.homedomotic.mobile.device.observedSummary
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.OutlinedButton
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
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.ConfigDocument
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.device.ControlDensity
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.device.DeviceRoles
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.controls.ProfileControls
import fr.homedomotic.mobile.ui.plan.SelectionMenu
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft
import org.json.JSONObject

@Composable
fun DeviceDetailScreen(
    state: MobileState,
    profile: DeviceProfile,
    currentRole: String,
    isFavorite: Boolean,
    onBack: () -> Unit,
    onSend: (String, Any) -> Unit,
    onFavorite: () -> Unit,
    onRoleChange: (String) -> Unit,
    onRename: (String) -> Unit,
    onRemove: () -> Unit,
    onMetrics: () -> Unit,
    onSaveSchedule: (String?, JSONObject) -> Unit = { _, _ -> },
    controller: MobileController? = null,
) {
    val device = profile.device
    val enabled = state.source != "Hors ligne" && device.availability != "offline"
    var renaming by remember(device.id) { mutableStateOf(false) }
    var deleting by remember(device.id) { mutableStateOf(false) }
    var newName by remember(device.id) { mutableStateOf(device.name) }
    val role = currentRole.takeIf { it in DeviceRoles.options } ?: "other"

    TextButton(onClick = onBack) { Text("‹ Retour") }
    Heading(
        device.name,
        if (device.availability == "offline") "Hors ligne · état non confirmé" else "État remonté par l’appareil"
    )
    TextButton(onClick = onFavorite) {
        Text(if (isFavorite) "★ Retirer des favoris" else "☆ Ajouter aux favoris")
    }
    if (state.source == "Pi local") TextButton(onClick = { renaming = true }) { Text("Renommer") }
    if (renaming) {
        AlertDialog(
            onDismissRequest = { renaming = false },
            title = { Text("Nom de l’appareil") },
            text = { OutlinedTextField(newName, { newName = it }, label = { Text("Nom · 1 à 80 caractères") }) },
            confirmButton = {
                TextButton(
                    onClick = { onRename(newName); renaming = false },
                    enabled = newName.trim().length in 1..80
                ) { Text("Enregistrer") }
            },
            dismissButton = { TextButton(onClick = { renaming = false }) { Text("Annuler") } }
        )
    }
    if (deleting) {
        AlertDialog(
            onDismissRequest = { deleting = false },
            title = { Text("Supprimer ${device.name} ?") },
            text = {
                Text(
                    "L’appareil sera oublié du réseau Zigbee et retiré de la maison. " +
                        "Pour le réutiliser ensuite, il faudra le réassocier."
                )
            },
            confirmButton = {
                TextButton(onClick = {
                    deleting = false
                    onRemove()
                }) { Text("Supprimer") }
            },
            dismissButton = { TextButton(onClick = { deleting = false }) { Text("Annuler") } }
        )
    }

    Tile {
        Text(profile.observedSummary(), fontSize = 20.sp, color = Gold, fontWeight = FontWeight.SemiBold)
        if (!device.stateFresh) Text("En attente d’un nouveau rapport de l’appareil.", color = Soft)
        if (device.powerProbablyCut) {
            Text("Alimentation probablement coupée ; une perte radio est aussi possible.", color = Danger)
        }
    }

    Tile {
        Text("Type d’appareil", fontWeight = FontWeight.SemiBold)
        val review = (device.needsReview || device.discoveredTypeId == "unverified") &&
            currentRole in setOf("other", "")
        Text(
            when {
                role == "remote" -> "Les télécommandes sont masquées de l’accueil."
                review ->
                    "${DeviceRoles.needsReviewLabel} — choisissez le type (prise, interrupteur, ampoule…)."
                else -> "Changez le type sans replacer l’appareil sur le plan."
            },
            color = Soft,
            fontSize = 13.sp
        )
        SelectionMenu(
            title = "Type",
            items = DeviceRoles.options,
            selected = role,
            label = DeviceRoles::label,
            id = { it }
        ) { onRoleChange(it) }
    }

    ProfileControls(profile, ControlDensity.Full, enabled, onSend, onMetrics = onMetrics)

    if (profile is DeviceProfile.Switch && controller != null) {
        PlugConsumptionChart(plug = device, devices = state.devices, controller = controller)
    }

    val showSchedule = profile is DeviceProfile.Light || profile is DeviceProfile.Switch
    if (showSchedule) {
        val schedule: ConfigDocument? = state.config.firstOrNull {
            it.kind == "device_schedule" && !it.deleted && it.data.optString("deviceId") == device.id
        }
        PowerScheduleSection(
            deviceId = device.id,
            existing = schedule,
            enabledUi = state.source != "Hors ligne",
            onSave = onSaveSchedule
        )
    }

    Text(
        "Après une commande, l’état affiché ne change que lorsque l’appareil rapporte sa nouvelle valeur.",
        color = Soft,
        fontSize = 12.sp,
        modifier = Modifier.fillMaxWidth()
    )

    if (state.source == "Pi local") {
        Tile {
            Text("Retirer de la maison", fontWeight = FontWeight.SemiBold, color = Danger)
            Text(
                "Oublie l’appareil côté Zigbee et le retire du plan. Disponible uniquement sur le Wi‑Fi du foyer.",
                color = Soft,
                fontSize = 13.sp
            )
            OutlinedButton(onClick = { deleting = true }, modifier = Modifier.fillMaxWidth()) {
                Text("Supprimer l’appareil", color = Danger)
            }
        }
    } else {
        Text(
            "Pour supprimer cet appareil du réseau Zigbee, rejoignez le Wi‑Fi du foyer et associez le Pi.",
            color = Soft,
            fontSize = 12.sp
        )
    }
}
