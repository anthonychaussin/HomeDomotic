package fr.homedomotic.mobile.ui.controls

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Button
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import fr.homedomotic.mobile.device.ControlDensity
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft

@Composable
fun CoverControls(
    profile: DeviceProfile.Cover,
    density: ControlDensity,
    enabled: Boolean,
    onSend: (String, Any) -> Unit
) {
    if (profile.estimatedCapabilities) {
        Text("Contrôles estimés depuis l’état de l’appareil.", color = Soft)
    }
    if (profile.canState) {
        Tile {
            Text("Volet", fontWeight = FontWeight.SemiBold)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                CoverAction("OPEN", "Ouvrir", profile, enabled, onSend, Modifier.weight(1f))
                CoverAction("STOP", "Stop", profile, enabled, onSend, Modifier.weight(1f))
                CoverAction("CLOSE", "Fermer", profile, enabled, onSend, Modifier.weight(1f))
            }
        }
    }
    if (profile.canPosition) {
        var position by remember(profile.device.id, profile.position) {
            mutableFloatStateOf((profile.position ?: 50).coerceIn(0, 100).toFloat())
        }
        Tile {
            Text("Ouverture · ${position.toInt()} %", fontWeight = FontWeight.SemiBold, color = Gold)
            Slider(
                value = position,
                onValueChange = { position = it },
                // Envoyer le % d’ouverture : l’API convertit vers le rouleau Z2M.
                onValueChangeFinished = { onSend("position", position.toInt()) },
                valueRange = 0f..100f,
                enabled = enabled
            )
        }
    }
    if (profile.canTilt) {
        var tilt by remember(profile.device.id, profile.tilt) {
            mutableFloatStateOf((profile.tilt ?: 50).coerceIn(0, 100).toFloat())
        }
        Tile {
            Text("Orientation des lames · ${tilt.toInt()} %", fontWeight = FontWeight.SemiBold, color = Gold)
            Slider(
                value = tilt,
                onValueChange = { tilt = it },
                onValueChangeFinished = { onSend("tilt", tilt.toInt()) },
                valueRange = 0f..100f,
                enabled = enabled
            )
        }
    }
    if (density == ControlDensity.Full && profile.advanced.isNotEmpty()) {
        Tile {
            Text("Avancé", fontWeight = FontWeight.SemiBold)
            profile.advanced.forEach { GenericCapabilityControl(it, profile.device, enabled, onSend) }
        }
    }
}

@Composable
private fun CoverAction(
    value: String,
    label: String,
    profile: DeviceProfile.Cover,
    enabled: Boolean,
    onSend: (String, Any) -> Unit,
    modifier: Modifier
) {
    val allowed = profile.stateValues.isEmpty() || value in profile.stateValues || value == "STOP"
    if (!allowed) return
    if (profile.state == value) {
        Button(onClick = { onSend("state", value) }, enabled = enabled, modifier = modifier) { Text(label) }
    } else {
        OutlinedButton(onClick = { onSend("state", value) }, enabled = enabled, modifier = modifier) { Text(label) }
    }
}
