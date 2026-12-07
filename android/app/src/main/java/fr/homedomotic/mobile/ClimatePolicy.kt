package fr.homedomotic.mobile

import org.json.JSONObject
import java.time.Instant

/** Miroir de climate_policy côté Pi : ignore T/HR après la date de bascule. */
object ClimatePolicy {
    fun ignoresTemperatureHumidity(config: List<ConfigDocument>, deviceId: String, atMs: Long = System.currentTimeMillis()): Boolean {
        val doc = config.firstOrNull { it.kind == "climate_policy" && !it.deleted } ?: return false
        val map = doc.data.optJSONObject("ignoreTemperatureHumidity") ?: return false
        val row = map.optJSONObject(deviceId) ?: return false
        val since = row.optString("since")
        if (since.isBlank()) return false
        val sinceMs = runCatching { Instant.parse(since).toEpochMilli() }.getOrElse {
            runCatching { Instant.parse(since.replace(" ", "T")).toEpochMilli() }.getOrDefault(Long.MAX_VALUE)
        }
        if (atMs < sinceMs) return false
        val until = row.optString("until")
        if (until.isNotBlank()) {
            val untilMs = runCatching { Instant.parse(until).toEpochMilli() }.getOrElse {
                runCatching { Instant.parse(until.replace(" ", "T")).toEpochMilli() }.getOrDefault(Long.MAX_VALUE)
            }
            if (atMs >= untilMs) return false
        }
        return true
    }

    fun stripLiveClimate(profile: fr.homedomotic.mobile.device.DeviceProfile, config: List<ConfigDocument>): fr.homedomotic.mobile.device.DeviceProfile {
        val sensor = profile as? fr.homedomotic.mobile.device.DeviceProfile.Sensor ?: return profile
        if (!ignoresTemperatureHumidity(config, sensor.device.id)) return profile
        return sensor.copy(temperature = null, humidity = null)
    }
}
