package fr.homedomotic.mobile

import org.json.JSONObject

interface MobileApi {
    fun devices(homeId: String): List<Device>
    fun send(homeId: String, deviceId: String, property: String, value: Any)
    fun recentCommands(homeId: String): List<String>
    fun history(homeId: String, deviceId: String): List<String>
    fun metricHours(homeId: String, deviceId: String, hours: Int): List<MetricHour>
    fun configItems(homeId: String): List<ConfigDocument>
    fun upsertConfig(homeId: String, item: ConfigDocument)
    fun presets(): List<PresetDocument>
    fun facts(homeId: String): Map<String, Any>
    fun requestSimulation(homeId: String, scenario: JSONObject, event: JSONObject): String
    fun simulationResult(id: String): JSONObject?
}

data class MetricHour(
    val property: String,
    val bucketStart: java.time.Instant,
    val minValue: Double?,
    val maxValue: Double?,
    val lastValue: Double?
)

data class LinkyPoint(
    val hour: java.time.Instant,
    val property: String,
    val start: java.time.Instant,
    val end: java.time.Instant,
    val first: Double,
    val last: Double,
    val minimum: Double,
    val maximum: Double,
    val average: Double,
    val samples: Long
)
