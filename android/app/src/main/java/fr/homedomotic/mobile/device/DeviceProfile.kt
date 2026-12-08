package fr.homedomotic.mobile.device

import android.os.SystemClock
import androidx.compose.runtime.*
import kotlinx.coroutines.delay
import androidx.compose.ui.graphics.Color
import fr.homedomotic.mobile.Device
import org.json.JSONObject
import java.util.Locale

enum class IconKind { Light, Sensor, Cover, Switch, Remote, Generic }

enum class ControlDensity { Compact, Full }

/** Rôles d’affectation alignés sur Domain (`ConfigValidator`) et le web. */
object DeviceRoles {
    val options = listOf(
        "light", "sensor", "presence", "plug", "shutter", "thermostat", "heater",
        "lock", "fan", "siren", "contact", "water_leak", "smoke", "air_quality",
        "remote", "other"
    )
    fun label(role: String): String = when (role) {
        "light" -> "Ampoule"
        "sensor" -> "Capteur"
        "presence" -> "Radar de présence"
        "plug" -> "Prise connectée"
        "shutter" -> "Volet électrique"
        "thermostat" -> "Thermostat"
        "heater" -> "Chauffage"
        "lock" -> "Serrure"
        "fan" -> "Ventilateur"
        "siren" -> "Sirène"
        "contact" -> "Contact porte / fenêtre"
        "water_leak" -> "Fuite d’eau"
        "smoke" -> "Fumée / gaz"
        "air_quality" -> "Qualité de l’air"
        "remote" -> "Télécommande (masquée)"
        "other" -> "Autre"
        else -> role
    }
    /** Libellé si découverte ambiguë (HOM-42). */
    const val needsReviewLabel = "À vérifier"
}

sealed class DeviceProfile {
    abstract val device: Device
    abstract val summary: String
    abstract val accentColor: Color?
    abstract val iconKind: IconKind
    abstract val estimatedCapabilities: Boolean
    abstract val advanced: List<CapabilityView>
    open val hideFromHome: Boolean get() = false

    data class Light(
        override val device: Device,
        val canPower: Boolean,
        val canBrightness: Boolean,
        val canColorTemp: Boolean,
        val canColor: Boolean,
        val powerOn: Boolean?,
        val brightnessPct: Int?,
        val colorTempMired: Int?,
        val colorHex: String?,
        val colorMode: String?,
        override val estimatedCapabilities: Boolean,
        override val advanced: List<CapabilityView>
    ) : DeviceProfile() {
        override val iconKind = IconKind.Light
        override val accentColor: Color? = when {
            powerOn == false -> Color(0xFF5A6470)
            colorMode == "xy" || colorMode == "hs" -> colorHex?.let { parseHex(it) }
            canColorTemp && colorTempMired != null -> parseHex(miredToApproxHex(colorTempMired))
            colorHex != null -> parseHex(colorHex)
            powerOn == true -> Color(0xFFF2C27A)
            else -> Color(0xFF7ADBCB)
        }
        override val summary: String = buildList {
            if (device.availability == "offline") add("Hors ligne")
            when (powerOn) {
                true -> add("Allumée")
                false -> add("Éteinte")
                null -> Unit
            }
            // Ne pas afficher luminosité/couleur quand éteint : ça donne l’impression
            // que l’état n’est pas à jour (« Éteinte · 100 % »).
            if (powerOn != false) {
                brightnessPct?.let { add("$it %") }
                when {
                    colorMode == "color_temp" || (colorTempMired != null && colorMode != "xy" && colorMode != "hs") ->
                        colorTempMired?.let { add(colorTempLabel(it)) }
                    colorHex != null -> add("couleur")
                }
            }
        }.joinToString(" · ").ifBlank { "Lumière" }
    }

    data class Sensor(
        override val device: Device,
        val temperature: Double?,
        val humidity: Double?,
        val illuminance: Double?,
        val occupancy: Boolean?,
        val battery: Int?,
        val tamper: Boolean?,
        val batteryLow: Boolean?,
        val contact: Boolean? = null,
        val waterLeak: Boolean? = null,
        val smoke: Boolean? = null,
        val gas: Boolean? = null,
        val co2: Double? = null,
        val voc: Double? = null,
        val pm25: Double? = null,
        override val estimatedCapabilities: Boolean,
        override val advanced: List<CapabilityView> = emptyList()
    ) : DeviceProfile() {
        override val iconKind = IconKind.Sensor
        override val accentColor = Color(0xFF7ADBCB)
        override val summary: String = buildList {
            if (device.availability == "offline") add("Hors ligne")
            temperature?.let { add("${formatTemperatureC(it)} °C") }
            humidity?.let { add("${formatNumber(it)} %") }
            when (occupancy) {
                true -> add("Présence")
                false -> add("Libre")
                null -> Unit
            }
            when (contact) {
                true -> add("Fermé")
                false -> add("Ouvert")
                null -> Unit
            }
            when (waterLeak) {
                true -> add("Fuite")
                false -> add("Sec")
                null -> Unit
            }
            when (smoke) {
                true -> add("Fumée")
                false -> add("OK")
                null -> Unit
            }
            if (gas == true) add("Gaz")
            co2?.let { add("${formatNumber(it)} ppm") }
            illuminance?.let { add("${formatNumber(it)} lx") }
            battery?.let { add("Batt. $it %") }
            if (batteryLow == true) add("Batterie faible")
            if (tamper == true) add("Altéré")
        }.joinToString(" · ").ifBlank { "Capteur" }
    }

    data class Cover(
        override val device: Device,
        val canState: Boolean,
        val canPosition: Boolean,
        /** Toujours vrai : position UI = % d’ouverture (100 − rouleau Z2M). */
        val closureScale: Boolean = true,
        val canTilt: Boolean,
        val state: String?,
        /** % d’ouverture humain (100 = ouvert). */
        val position: Int?,
        val rollerPosition: Int? = null,
        val tilt: Int?,
        val stateValues: List<String>,
        override val estimatedCapabilities: Boolean,
        override val advanced: List<CapabilityView>
    ) : DeviceProfile() {
        override val iconKind = IconKind.Cover
        override val accentColor = Color(0xFFB8C6D2)
        override val summary: String = buildList {
            if (device.availability == "offline") add("Hors ligne")
            state?.let {
                add(
                    when (it) {
                        "OPEN" -> "Ouvert"
                        "CLOSE" -> "Fermé"
                        "PARTIAL", "Partiellement ouvert" -> "Partiellement ouvert"
                        else -> it
                    }
                )
            }
            position?.let { add("$it %") }
            tilt?.let { add("Lames $it %") }
        }.joinToString(" · ").ifBlank { "Volet" }
    }

    data class Switch(
        override val device: Device,
        val powerOn: Boolean?,
        val powerWatts: Double?,
        val stateValues: List<String>,
        override val estimatedCapabilities: Boolean,
        override val advanced: List<CapabilityView>
    ) : DeviceProfile() {
        override val iconKind = IconKind.Switch
        override val accentColor = if (powerOn == true) Color(0xFFF2C27A) else Color(0xFF5A6470)
        override val summary: String = buildList {
            when {
                device.availability == "offline" -> add("Hors ligne")
                powerOn == true -> add("Allumée")
                powerOn == false -> add("Éteinte")
                else -> add("Prise")
            }
            powerWatts?.let { add("${formatNumber(it)} W") }
        }.joinToString(" · ")
    }

    data class Remote(
        override val device: Device
    ) : DeviceProfile() {
        override val iconKind = IconKind.Remote
        override val accentColor = Color(0xFF6E6670)
        override val estimatedCapabilities = false
        override val advanced = emptyList<CapabilityView>()
        override val hideFromHome = true
        override val summary: String =
            if (device.availability == "offline") "Hors ligne" else "Télécommande"
    }

    data class Generic(
        override val device: Device,
        val writable: List<CapabilityView>,
        val readableSummary: String,
        override val estimatedCapabilities: Boolean
    ) : DeviceProfile() {
        override val iconKind = IconKind.Generic
        override val accentColor = Color(0xFFB8C6D2)
        override val advanced = writable
        override val summary = when {
            device.availability == "offline" -> "Hors ligne"
            readableSummary.isNotBlank() -> readableSummary
            writable.isNotEmpty() -> "${writable.size} contrôle(s)"
            else -> "Appareil"
        }
    }

    companion object {
        fun resolve(device: Device, role: String? = null, closureScale: Boolean = true): DeviceProfile {
            if (role == "remote") return Remote(device)
            val state = device.stateJson()
            val caps = parseCapabilities(device.capabilities)
            val estimated = caps.isEmpty()
            // Capacités Z2M → uniquement wrables déclarées ; sans caps, n’inférer que si rôle manuel.
            val writable = if (caps.isNotEmpty()) {
                caps.filter { it.canWrite && it.property !in setOf("action", "click", "button") }
            } else if (!role.isNullOrBlank()) {
                inferWritable(state, role)
            } else {
                emptyList()
            }
            val byProperty = writable.associateBy { it.property }

            fun hasWrite(property: String) = byProperty.containsKey(property)
            fun hasStateValue(vararg keys: String) = keys.any { state.has(it) }

            val looksLight = hasWrite("brightness") || hasWrite("color_temp") || hasWrite("color") ||
                hasStateValue("brightness", "color_temp", "color") ||
                role == "light" ||
                (hasWrite("state") && state.optString("state") in setOf("ON", "OFF") &&
                    (hasStateValue("brightness") || role == "light"))

            val looksCover = hasWrite("position") || hasWrite("tilt") ||
                state.optString("state") in setOf("OPEN", "CLOSE") ||
                role == "shutter" ||
                (hasWrite("state") && byProperty["state"]?.values?.any { it in listOf("OPEN", "CLOSE") } == true)

            val typeId = device.discoveredTypeId
            val looksSensor = hasStateValue(
                "temperature", "humidity", "occupancy", "presence", "illuminance",
                "contact", "water_leak", "smoke", "gas", "co2", "voc", "pm25", "pm10"
            ) || role == "sensor" || role in setOf("contact", "water_leak", "smoke", "air_quality") ||
                typeId in setOf(
                    "climate_sensor", "presence", "contact", "water_leak", "smoke", "air_quality"
                )

            val looksSwitch = role == "plug" ||
                (hasWrite("state") && !looksLight && !looksCover &&
                    (byProperty["state"]?.values?.any { it in listOf("ON", "OFF") } == true ||
                        state.optString("state") in setOf("ON", "OFF")))

            // Thermostat / lock / fan / sirène → Generic (contrôles depuis exposes).
            if (role in setOf("thermostat", "lock", "fan", "siren") ||
                typeId in setOf("thermostat", "lock", "fan", "siren")
            ) {
                return Generic(device, writable.sortedForUi(), readableSummary(state), estimated)
            }

            return when {
                looksLight -> lightProfile(device, state, writable, estimated)
                looksCover -> coverProfile(device, state, writable, estimated, closureScale = true)
                looksSensor && writable.isEmpty() -> sensorProfile(device, state, estimated, emptyList())
                looksSensor && !looksSwitch -> sensorProfile(device, state, estimated, writable.sortedForUi())
                looksSwitch -> Switch(
                    device = device,
                    powerOn = when (state.optString("state")) { "ON" -> true; "OFF" -> false; else -> null },
                    powerWatts = state.capDouble("power"),
                    stateValues = byProperty["state"]?.values?.ifEmpty { listOf("ON", "OFF") } ?: listOf("ON", "OFF"),
                    estimatedCapabilities = estimated,
                    advanced = writable.filter { it.property != "state" }
                )
                writable.isNotEmpty() -> Generic(device, writable, readableSummary(state), estimated)
                looksSensor -> sensorProfile(device, state, estimated, writable.sortedForUi())
                else -> Generic(device, emptyList(), readableSummary(state), estimated)
            }
        }

        private fun lightProfile(
            device: Device,
            state: JSONObject,
            writable: List<CapabilityView>,
            estimated: Boolean
        ): Light {
            val props = writable.map { it.property }.toSet()
            val canPower = "state" in props || state.has("state")
            val canBrightness = "brightness" in props || state.has("brightness")
            val canColorTemp = "color_temp" in props || state.has("color_temp")
            val canColor = "color" in props || state.has("color")
            val brightness = if (state.has("brightness")) state.optInt("brightness") else null
            val mired = if (state.has("color_temp")) state.optInt("color_temp") else null
            val advancedKeys = setOf("state", "brightness", "color_temp", "color")
            return Light(
                device = device,
                canPower = canPower,
                canBrightness = canBrightness,
                canColorTemp = canColorTemp,
                canColor = canColor,
                powerOn = when (state.optString("state")) { "ON" -> true; "OFF" -> false; else -> null },
                brightnessPct = brightness?.let { brightnessToPct(it) },
                colorTempMired = mired,
                colorHex = extractColorHex(state),
                colorMode = state.optString("color_mode").ifBlank { null },
                estimatedCapabilities = estimated,
                advanced = writable.filter { it.property !in advancedKeys }
            )
        }

        private fun coverProfile(
            device: Device,
            state: JSONObject,
            writable: List<CapabilityView>,
            estimated: Boolean,
            closureScale: Boolean
        ): Cover {
            val byProperty = writable.associateBy { it.property }
            val stateValues = byProperty["state"]?.values?.ifEmpty { listOf("OPEN", "CLOSE", "STOP") }
                ?: listOf("OPEN", "CLOSE", "STOP")
            val roller = (state.opt("position") as? Number)?.toDouble()
                ?.takeIf { it in 0.0..100.0 }?.let { Math.round(it).toInt() }
            // UI = % d’ouverture (100 − déploiement rouleau Z2M)
            val openPercent = roller?.let { (100 - it).coerceIn(0, 100) }
            val derivedState = when {
                !device.stateFresh || device.availability == "offline" -> "Position inconnue"
                openPercent == null -> "Position inconnue"
                openPercent == 100 -> "OPEN"
                openPercent == 0 -> "CLOSE"
                else -> "Partiellement ouvert"
            }
            return Cover(
                closureScale = closureScale,
                device = device,
                canState = "state" in byProperty || state.has("state"),
                canPosition = "position" in byProperty || state.has("position"),
                canTilt = "tilt" in byProperty || state.has("tilt"),
                state = derivedState,
                position = openPercent,
                rollerPosition = roller,
                tilt = if (state.has("tilt")) state.optInt("tilt") else null,
                stateValues = stateValues,
                estimatedCapabilities = estimated,
                advanced = writable.filter { it.property !in setOf("state", "position", "tilt") }
            )
        }

        private fun sensorProfile(
            device: Device,
            state: JSONObject,
            estimated: Boolean,
            advanced: List<CapabilityView>
        ) = Sensor(
            device = device,
            temperature = state.capDouble("temperature") ?: state.capDouble("local_temperature"),
            humidity = state.capDouble("humidity"),
            illuminance = state.capDouble("illuminance"),
            occupancy = when {
                state.has("occupancy") -> state.optBoolean("occupancy")
                state.has("presence") -> state.optBoolean("presence")
                else -> null
            },
            battery = if (state.has("battery")) state.optInt("battery") else null,
            tamper = if (state.has("tamper")) state.optBoolean("tamper") else null,
            batteryLow = if (state.has("battery_low")) state.optBoolean("battery_low") else null,
            contact = if (state.has("contact")) state.optBoolean("contact") else null,
            waterLeak = if (state.has("water_leak")) state.optBoolean("water_leak") else null,
            smoke = if (state.has("smoke")) state.optBoolean("smoke") else null,
            gas = if (state.has("gas")) state.optBoolean("gas") else null,
            co2 = state.capDouble("co2"),
            voc = state.capDouble("voc"),
            pm25 = state.capDouble("pm25"),
            estimatedCapabilities = estimated,
            advanced = advanced
        )

        private fun inferWritable(state: JSONObject, role: String?): List<CapabilityView> {
            val inferred = mutableListOf<CapabilityView>()
            fun add(property: String, type: String, min: Double? = null, max: Double? = null, values: List<String> = emptyList()) {
                inferred += CapabilityView(property, type, true, true, min, max, null, null, values, JSONObject())
            }
            when {
                role == "shutter" || state.optString("state") in setOf("OPEN", "CLOSE") || state.has("position") -> {
                    add("state", "enum", values = listOf("OPEN", "CLOSE", "STOP"))
                    if (state.has("position") || role == "shutter") add("position", "numeric", 0.0, 100.0)
                    if (state.has("tilt")) add("tilt", "numeric", 0.0, 100.0)
                }
                state.has("brightness") || state.has("color_temp") || state.has("color") || role == "light" -> {
                    add("state", "binary", values = listOf("ON", "OFF"))
                    if (state.has("brightness") || role == "light") add("brightness", "numeric", 0.0, 254.0)
                    if (state.has("color_temp") || role == "light") add("color_temp", "numeric", 153.0, 370.0)
                    if (state.has("color") || role == "light") add("color", "unknown")
                }
                role == "plug" || state.optString("state") in setOf("ON", "OFF") ->
                    add("state", "binary", values = listOf("ON", "OFF"))
            }
            return inferred
        }

        private fun readableSummary(state: JSONObject): String = buildList {
            state.capDouble("temperature")?.let { add("${formatTemperatureC(it)} °C") }
            state.capDouble("humidity")?.let { add("${formatNumber(it)} %") }
            if (state.has("state")) add(state.optString("state"))
        }.joinToString(" · ")

        /** Affichage °C : une décimale, arrondi (stockage inchangé). */
        fun formatTemperatureC(value: Double): String =
            String.format(Locale.FRANCE, "%.1f", Math.round(value * 10.0) / 10.0)

        private fun formatNumber(value: Double): String =
            if (value == value.toLong().toDouble()) value.toLong().toString() else "%.1f".format(value)

        private fun parseHex(hex: String): Color? = runCatching {
            val cleaned = hex.removePrefix("#")
            Color(("FF$cleaned").toLong(16))
        }.getOrNull()
    }
}

@Composable
fun DeviceProfile.observedSummary(): String {
    if (this !is DeviceProfile.Cover) return summary
    var previous by remember(device.id) { mutableStateOf<Int?>(null) }
    var observedAt by remember(device.id) { mutableLongStateOf(0L) }
    var movement by remember(device.id) { mutableStateOf<String?>(null) }
    LaunchedEffect(device.id, position, state) {
        val now = SystemClock.elapsedRealtime()
        val last = previous
        // position = % ouverture : hausse = ouverture
        movement = if (position != null && last != null &&
            now - observedAt < 20000 && position != last) {
            if (position > last) "Ouverture en cours" else "Fermeture en cours"
        } else null
        previous = if (state == "Position inconnue") null else position
        observedAt = now
        CoverMotion.mark(device.id, movement)
        if (movement != null) {
            delay(15000)
            movement = null
            CoverMotion.mark(device.id, null)
        }
    }
    return movement?.let { summary.replace("Partiellement ouvert", it) } ?: summary
}

/** Convertit un % d’ouverture UI vers la position rouleau Z2M. */
fun openPercentToRoller(openPercent: Int): Int = (100 - openPercent.coerceIn(0, 100)).coerceIn(0, 100)

/** Mouvement observé pour le clic Accueil (STOP si en cours). */
object CoverMotion {
    @Volatile private var untilById = mapOf<String, Pair<String, Long>>()
    fun mark(deviceId: String, label: String?) {
        untilById = if (label == null) untilById - deviceId
        else untilById + (deviceId to (label to SystemClock.elapsedRealtime() + 15_000))
    }
    fun current(deviceId: String): String? {
        val entry = untilById[deviceId] ?: return null
        if (SystemClock.elapsedRealtime() > entry.second) {
            untilById = untilById - deviceId
            return null
        }
        return entry.first
    }
}
