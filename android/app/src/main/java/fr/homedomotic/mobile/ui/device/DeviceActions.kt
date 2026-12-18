package fr.homedomotic.mobile.ui.device

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Lightbulb
import androidx.compose.material.icons.rounded.Blinds
import androidx.compose.material.icons.rounded.BlindsClosed
import androidx.compose.material.icons.rounded.DeviceUnknown
import androidx.compose.material.icons.rounded.DoorFront
import androidx.compose.material.icons.rounded.Lightbulb
import androidx.compose.material.icons.rounded.Power
import androidx.compose.material.icons.rounded.PowerOff
import androidx.compose.material.icons.rounded.Sensors
import androidx.compose.material.icons.rounded.SettingsRemote
import androidx.compose.material.icons.rounded.Thermostat
import androidx.compose.material.icons.rounded.WaterDrop
import androidx.compose.ui.graphics.vector.ImageVector
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.device.CoverMotion
import fr.homedomotic.mobile.device.DeviceProfile

/** Icône Material selon le type ET l'état (ampoule pleine/vide, volet ouvert/fermé…). */
fun deviceIcon(profile: DeviceProfile): ImageVector = when (profile) {
    is DeviceProfile.Light -> if (profile.powerOn == true) Icons.Rounded.Lightbulb else Icons.Outlined.Lightbulb
    is DeviceProfile.Switch -> if (profile.powerOn == true) Icons.Rounded.Power else Icons.Rounded.PowerOff
    is DeviceProfile.Cover -> if (profile.isClosed()) Icons.Rounded.BlindsClosed else Icons.Rounded.Blinds
    is DeviceProfile.Sensor -> when {
        profile.contact != null -> Icons.Rounded.DoorFront
        profile.waterLeak != null -> Icons.Rounded.WaterDrop
        profile.temperature != null -> Icons.Rounded.Thermostat
        else -> Icons.Rounded.Sensors
    }
    is DeviceProfile.Remote -> Icons.Rounded.SettingsRemote
    is DeviceProfile.Generic -> Icons.Rounded.DeviceUnknown
}

/** Volet considéré fermé (≤ 10 % d'ouverture). */
fun DeviceProfile.Cover.isClosed(): Boolean = state == "CLOSE" || (position != null && position <= 10)

/** Volet considéré ouvert (pour le résumé maison). */
fun DeviceProfile.Cover.isOpen(): Boolean = position != null && position > 10

/** « Allumé » au sens visuel : lumière ou prise ON. */
fun DeviceProfile.isActive(): Boolean = when (this) {
    is DeviceProfile.Light -> powerOn == true
    is DeviceProfile.Switch -> powerOn == true
    is DeviceProfile.Cover -> isOpen()
    is DeviceProfile.Sensor -> occupancy == true || contact == false || waterLeak == true || smoke == true
    else -> false
}

/**
 * Action d'un tap sur l'icône : bascule directe pour lumière / prise / volet.
 * Renvoie false si l'appareil demande la feuille rapide (pas d'action simple).
 */
fun primaryAction(profile: DeviceProfile, controller: MobileController): Boolean {
    if (profile.device.availability == "offline") return false
    return when (profile) {
        is DeviceProfile.Light -> profile.canPower.also {
            if (it) controller.send(profile.device, "state", if (profile.powerOn == true) "OFF" else "ON")
        }
        is DeviceProfile.Switch -> {
            controller.send(profile.device, "state", if (profile.powerOn == true) "OFF" else "ON")
            true
        }
        is DeviceProfile.Cover -> {
            if (!profile.canState) return false
            val values = profile.stateValues
            val moving = CoverMotion.current(profile.device.id)
            if (moving != null && (values.isEmpty() || "STOP" in values)) {
                controller.send(profile.device, "state", "STOP")
                return true
            }
            val openOk = values.isEmpty() || "OPEN" in values
            val closeOk = values.isEmpty() || "CLOSE" in values
            if (!openOk || !closeOk) return false
            controller.send(profile.device, "state", if (profile.isClosed()) "OPEN" else "CLOSE")
            true
        }
        else -> false
    }
}
