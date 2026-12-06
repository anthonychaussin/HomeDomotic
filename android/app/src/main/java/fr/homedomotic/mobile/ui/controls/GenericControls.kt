package fr.homedomotic.mobile.ui.controls

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.material3.Button
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import fr.homedomotic.mobile.Device
import fr.homedomotic.mobile.device.CapabilityView
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.device.capabilityLabel
import fr.homedomotic.mobile.device.capabilityValueLabel
import fr.homedomotic.mobile.device.formatCapabilityValue
import fr.homedomotic.mobile.device.stateJson
import fr.homedomotic.mobile.device.uiRange
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft
import org.json.JSONObject
import kotlin.math.round

@Composable
fun GenericControls(
    profile: DeviceProfile.Generic,
    enabled: Boolean,
    onSend: (String, Any) -> Unit
) {
    if (profile.writable.isEmpty()) {
        Tile {
            Text(profile.summary, fontWeight = FontWeight.SemiBold, color = Gold)
            Text("Cet appareil n’expose pas de commande. Ses mesures restent consultables.", color = Soft)
        }
        return
    }
    profile.writable.forEach { capability ->
        GenericCapabilityControl(capability, profile.device, enabled, onSend)
    }
}

@Composable
fun GenericCapabilityControl(
    capability: CapabilityView,
    device: Device,
    enabled: Boolean,
    onSend: (String, Any) -> Unit
) {
    val values = device.stateJson()
    val property = capability.property
    val reported = if (values.has(property) && !values.isNull(property)) values.opt(property) else null
    Tile {
        Text(capabilityLabel(property), fontWeight = FontWeight.SemiBold)
        Text("Actuel : ${formatCapabilityValue(property, reported, capability.unit)}", color = Soft)
        when (capability.type) {
            "binary" -> Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                fun decoded(index: Int): Any {
                    val option = capability.values.getOrNull(index)
                    return when (option) {
                        "true" -> true
                        "false" -> false
                        null -> if (index == 0) "ON" else "OFF"
                        else -> option
                    }
                }
                val onLabel = if (property == "state") "Allumer" else "Activé"
                val offLabel = if (property == "state") "Éteindre" else "Désactivé"
                Button(onClick = { onSend(property, decoded(0)) }, enabled = enabled) { Text(onLabel) }
                OutlinedButton(onClick = { onSend(property, decoded(1)) }, enabled = enabled) { Text(offLabel) }
            }
            "numeric" -> {
                val currentValue = values.optDouble(property, Double.NaN).takeIf { !it.isNaN() }
                val (min, max) = capability.uiRange(currentValue)
                if (max > min) {
                    var current by remember(device.id, property, currentValue) {
                        mutableFloatStateOf((currentValue ?: min.toDouble()).toFloat().coerceIn(min, max))
                    }
                    val step = capability.step?.takeIf { it > 0 } ?: 1.0
                    val snapped = (min + round((current - min) / step.toFloat()) * step).coerceIn(min.toDouble(), max.toDouble())
                    Text(formatCapabilityValue(property, if (step < 1) snapped else snapped.toInt(), capability.unit), color = Gold)
                    Slider(
                        value = current,
                        onValueChange = { current = it },
                        onValueChangeFinished = { onSend(property, if (step < 1) snapped else snapped.toInt()) },
                        valueRange = min..max,
                        enabled = enabled
                    )
                }
            }
            "enum" -> capability.values.take(12).forEach { value ->
                OutlinedButton(onClick = { onSend(property, value) }, enabled = enabled) {
                    Text(capabilityValueLabel(property, value))
                }
            }
            "composite", "color", "unknown" -> if (property == "color") {
                val presets = listOf("#FFAA66", "#FFE08A", "#FFFFFF", "#7ADBCB", "#6B8CAE", "#E07A7A")
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    presets.forEach { hex ->
                        OutlinedButton(onClick = { onSend(property, JSONObject().put("hex", hex)) }, enabled = enabled) {
                            Text(hex)
                        }
                    }
                }
            } else if (property == "warning" && capability.values.isNotEmpty()) {
                capability.values.take(12).forEach { value ->
                    OutlinedButton(onClick = { onSend(property, value) }, enabled = enabled) { Text(value) }
                }
            } else {
                Text("Composite non rendu dans l’UI.", color = Soft)
            }
            else -> Text("Contrôle avancé non disponible pour ce type.", color = Soft)
        }
    }
}
