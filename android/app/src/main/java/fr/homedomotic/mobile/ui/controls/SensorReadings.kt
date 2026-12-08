package fr.homedomotic.mobile.ui.controls

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft
import java.util.Locale

@Composable
fun SensorReadings(profile: DeviceProfile.Sensor, onMetrics: (() -> Unit)? = null) {
    Tile {
        Text("Mesures", fontWeight = FontWeight.SemiBold, fontSize = 19.sp)
        Reading("Température", profile.temperature?.let { "${fmtTemp(it)} °C" })
        Reading("Humidité", profile.humidity?.let { "${fmt(it)} %" })
        Reading("Luminosité", profile.illuminance?.let { "${fmt(it)} lx" })
        Reading("Présence", when (profile.occupancy) {
            true -> "Détectée"
            false -> "Absente"
            null -> null
        })
        Reading("Contact", when (profile.contact) {
            true -> "Fermé"
            false -> "Ouvert"
            null -> null
        })
        Reading("Fuite", when (profile.waterLeak) {
            true -> "Détectée"
            false -> "Sec"
            null -> null
        })
        Reading("Fumée", when (profile.smoke) {
            true -> "Détectée"
            false -> "OK"
            null -> null
        })
        if (profile.gas == true) Reading("Gaz", "Détecté")
        Reading("CO₂", profile.co2?.let { "${fmt(it)} ppm" })
        Reading("COV", profile.voc?.let { fmt(it) })
        Reading("PM2.5", profile.pm25?.let { fmt(it) })
        Reading("Batterie", profile.battery?.let { "$it %" })
        if (profile.batteryLow == true) Text("Batterie faible", color = Danger)
        if (profile.tamper == true) Text("Capteur altéré", color = Danger)
        onMetrics?.let {
            OutlinedButton(onClick = it, modifier = Modifier.fillMaxWidth()) { Text("Voir les courbes") }
        }
    }
}

@Composable
private fun Reading(label: String, value: String?) {
    if (value == null) return
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        Text(label, color = Soft)
        Text(value, color = Gold, fontWeight = FontWeight.SemiBold)
    }
}

private fun fmtTemp(value: Double): String =
    String.format(Locale.FRANCE, "%.1f", Math.round(value * 10.0) / 10.0)

private fun fmt(value: Double): String =
    if (value == value.toLong().toDouble()) value.toLong().toString() else "%.1f".format(value)
