package fr.homedomotic.mobile.ui.controls

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import fr.homedomotic.mobile.device.ControlDensity
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.device.colorTempLabel
import fr.homedomotic.mobile.device.pctToBrightness
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft
import org.json.JSONObject

@Composable
fun LightControls(
    profile: DeviceProfile.Light,
    density: ControlDensity,
    enabled: Boolean,
    onSend: (String, Any) -> Unit
) {
    var mode by remember(profile.device.id, profile.colorMode) {
        mutableStateOf(
            when (profile.colorMode) {
                "xy", "hs" -> 1
                else -> 0
            }
        )
    }
    var brightness by remember(profile.device.id, profile.brightnessPct) {
        mutableFloatStateOf((profile.brightnessPct ?: 80).toFloat())
    }
    var warmth by remember(profile.device.id, profile.colorTempMired) {
        mutableFloatStateOf((profile.colorTempMired ?: 300).coerceIn(153, 370).toFloat())
    }
    var selectedHex by remember(profile.device.id, profile.colorHex) {
        mutableStateOf(profile.colorHex ?: "#FFAA66")
    }

    if (profile.estimatedCapabilities) {
        Text("Contrôles estimés depuis l’état de l’appareil.", color = Soft)
    }

    if (profile.canPower) {
        Tile {
            Text("Alimentation", fontWeight = FontWeight.SemiBold)
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.fillMaxWidth()) {
                Button(
                    onClick = { onSend("state", "ON") },
                    enabled = enabled,
                    modifier = Modifier.weight(1f)
                ) { Text(if (profile.powerOn == true) "Allumée" else "Allumer") }
                OutlinedButton(
                    onClick = { onSend("state", "OFF") },
                    enabled = enabled,
                    modifier = Modifier.weight(1f)
                ) { Text("Éteindre") }
            }
        }
    }

    if (profile.canBrightness) {
        Tile {
            Text("Luminosité · ${brightness.toInt()} %", fontWeight = FontWeight.SemiBold, color = Gold)
            Slider(
                value = brightness,
                onValueChange = { brightness = it },
                onValueChangeFinished = { onSend("brightness", pctToBrightness(brightness.toInt())) },
                valueRange = 1f..100f,
                enabled = enabled
            )
        }
    }

    if (profile.canColorTemp || profile.canColor) {
        Tile {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                if (profile.canColorTemp) {
                    FilterChip(selected = mode == 0, onClick = { mode = 0 }, label = { Text("Blanc") })
                }
                if (profile.canColor) {
                    FilterChip(selected = mode == 1, onClick = { mode = 1 }, label = { Text("Couleur") })
                }
            }
            if (mode == 0 && profile.canColorTemp) {
                Text("Chaleur · ${colorTempLabel(warmth.toInt())}", color = Soft)
                Slider(
                    value = warmth,
                    onValueChange = { warmth = it },
                    onValueChangeFinished = { onSend("color_temp", warmth.toInt()) },
                    valueRange = 153f..370f,
                    enabled = enabled
                )
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf(153 to "Lecture", 250 to "Neutre", 370 to "Détente").forEach { (value, label) ->
                        OutlinedButton(onClick = {
                            warmth = value.toFloat()
                            onSend("color_temp", value)
                        }, enabled = enabled) { Text(label) }
                    }
                }
            }
            if (mode == 1 && profile.canColor) {
                ColorControls(selectedHex = selectedHex, enabled = enabled) { hex ->
                    selectedHex = hex
                    onSend("color", JSONObject().put("hex", hex))
                }
            }
        }
    }

    if (density == ControlDensity.Full && profile.advanced.isNotEmpty()) {
        Tile {
            Text("Avancé", fontWeight = FontWeight.SemiBold)
            profile.advanced.forEach { capability ->
                GenericCapabilityControl(capability, profile.device, enabled, onSend)
            }
        }
    }
}
