package fr.homedomotic.mobile.ui.controls

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Button
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import fr.homedomotic.mobile.device.ControlDensity
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Soft

@Composable
fun ProfileControls(
    profile: DeviceProfile,
    density: ControlDensity,
    enabled: Boolean,
    onSend: (String, Any) -> Unit,
    onMetrics: (() -> Unit)? = null
) {
    when (profile) {
        is DeviceProfile.Light -> LightControls(profile, density, enabled, onSend)
        is DeviceProfile.Cover -> CoverControls(profile, density, enabled, onSend)
        is DeviceProfile.Sensor -> {
            SensorReadings(profile, onMetrics = if (density == ControlDensity.Full) onMetrics else null)
            if (density == ControlDensity.Full && profile.advanced.isNotEmpty()) {
                Text("Réglages", fontWeight = FontWeight.SemiBold)
                profile.advanced.forEach { GenericCapabilityControl(it, profile.device, enabled, onSend) }
            }
        }
        is DeviceProfile.Switch -> SwitchControls(profile, enabled, onSend)
        is DeviceProfile.Remote -> Tile {
            Text(
                "Les télécommandes sont masquées de l’accueil. Changez le type ci-dessus pour les réafficher.",
                color = Soft
            )
        }
        is DeviceProfile.Generic -> GenericControls(profile, enabled, onSend)
    }
}

@Composable
private fun SwitchControls(
    profile: DeviceProfile.Switch,
    enabled: Boolean,
    onSend: (String, Any) -> Unit
) {
    if (profile.estimatedCapabilities) {
        Text("Contrôles estimés depuis l’état de l’appareil.", color = Soft)
    }
    Tile {
        Text("Alimentation", fontWeight = FontWeight.SemiBold)
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.fillMaxWidth()) {
            Button(onClick = { onSend("state", "ON") }, enabled = enabled, modifier = Modifier.weight(1f)) {
                Text(if (profile.powerOn == true) "Allumée" else "Allumer")
            }
            OutlinedButton(onClick = { onSend("state", "OFF") }, enabled = enabled, modifier = Modifier.weight(1f)) {
                Text("Éteindre")
            }
        }
    }
    if (profile.advanced.isNotEmpty()) {
        profile.advanced.forEach { GenericCapabilityControl(it, profile.device, enabled, onSend) }
    }
}
