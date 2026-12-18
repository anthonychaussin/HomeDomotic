package fr.homedomotic.mobile.ui.rooms

import fr.homedomotic.mobile.ClimatePolicy
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.ui.device.isOpen

/** Une pièce avec TOUS ses appareils visibles (télécommandes exclues) et ses favoris. */
data class RoomView(
    val roomId: String?,
    val name: String,
    val devices: List<DeviceProfile>,
    val favorites: List<DeviceProfile>
) {
    private val online get() = devices.filter { it.device.availability != "offline" }
    val lights get() = devices.filterIsInstance<DeviceProfile.Light>()
    val lightsOn get() = online.filterIsInstance<DeviceProfile.Light>().count { it.powerOn == true }
    val covers get() = devices.filterIsInstance<DeviceProfile.Cover>()
    val coversOpen get() = online.filterIsInstance<DeviceProfile.Cover>().count { it.isOpen() }
    val switches get() = devices.filterIsInstance<DeviceProfile.Switch>()
    val sensors get() = devices.filterIsInstance<DeviceProfile.Sensor>()
    val others get() = devices.filterIsInstance<DeviceProfile.Generic>()
    val temperature: Double? get() = online.filterIsInstance<DeviceProfile.Sensor>().mapNotNull { it.temperature }.average0()
    val humidity: Double? get() = online.filterIsInstance<DeviceProfile.Sensor>().mapNotNull { it.humidity }.average0()
    val occupied get() = online.filterIsInstance<DeviceProfile.Sensor>().any { it.occupancy == true }
    val offline get() = devices.count { it.device.availability == "offline" }
}

private fun List<Double>.average0(): Double? = if (isEmpty()) null else average()

fun buildRooms(state: MobileState): List<RoomView> {
    val rooms = state.config.filter { it.kind == "room" && !it.deleted }.sortedBy { it.data.optString("name") }
    val byDevice = state.config.filter { it.kind == "assignment" && !it.deleted }
        .associateBy { it.data.optString("deviceId") }
    val grouped = linkedMapOf<String?, MutableList<DeviceProfile>>()
    rooms.forEach { grouped[it.id] = mutableListOf() }
    state.devices.sortedBy { it.name.lowercase() }.forEach { device ->
        val assignment = byDevice[device.id]?.data
        val role = assignment?.optString("role")?.ifBlank { null }
        if (role == "remote") return@forEach
        val profile = ClimatePolicy.stripLiveClimate(
            DeviceProfile.resolve(device, role, assignment?.optString("coverPositionScale") == "closure"),
            state.config
        )
        if (profile.hideFromHome) return@forEach
        val roomId = assignment?.optString("roomId")?.takeIf { id -> rooms.any { it.id == id } }
        grouped.getOrPut(roomId) { mutableListOf() }.add(profile)
    }
    return buildList {
        rooms.forEach { room ->
            val items = grouped[room.id].orEmpty()
            if (items.isNotEmpty()) add(RoomView(room.id, room.data.optString("name"), items, items.filter { it.device.id in state.favorites }))
        }
        val orphan = grouped[null].orEmpty()
        if (orphan.isNotEmpty()) add(RoomView(null, "Non rangés", orphan, orphan.filter { it.device.id in state.favorites }))
    }
}

/** Résumé maison calculé localement. */
data class HouseStats(
    val lightsOn: Int,
    val coversOpen: Int,
    val coversTotal: Int,
    val tempAvg: Double?,
    val tempMin: Double?,
    val tempMax: Double?,
    val offline: Int,
    val batteryLow: Int,
    val alarms: List<String>
)

fun houseStats(rooms: List<RoomView>): HouseStats {
    val all = rooms.flatMap { it.devices }
    val roomTemps = rooms.filter { it.roomId != null }.mapNotNull { it.temperature }
    val sensors = all.filterIsInstance<DeviceProfile.Sensor>().filter { it.device.availability != "offline" }
    return HouseStats(
        lightsOn = rooms.sumOf { it.lightsOn },
        coversOpen = rooms.sumOf { it.coversOpen },
        coversTotal = rooms.sumOf { it.covers.size },
        tempAvg = roomTemps.average0(),
        tempMin = roomTemps.minOrNull(),
        tempMax = roomTemps.maxOrNull(),
        offline = all.count { it.device.availability == "offline" },
        batteryLow = sensors.count { it.batteryLow == true || (it.battery != null && it.battery <= 15) },
        alarms = sensors.mapNotNull {
            when {
                it.waterLeak == true -> "Fuite : ${it.device.name}"
                it.smoke == true -> "Fumée : ${it.device.name}"
                it.gas == true -> "Gaz : ${it.device.name}"
                else -> null
            }
        }
    )
}
