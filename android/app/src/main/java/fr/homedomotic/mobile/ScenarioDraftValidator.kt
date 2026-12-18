package fr.homedomotic.mobile

import org.json.JSONArray
import org.json.JSONObject

/** Vérification immédiate du formulaire ; le Pi garde la validation faisant autorité. */
internal object ScenarioDraftValidator {
    private val property = Regex("[A-Za-z][A-Za-z0-9_]*")
    private val clock = Regex("(?:[01][0-9]|2[0-3]):[0-5][0-9]")
    private val uuid = Regex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")
    private val operators = setOf("eq", "lt", "lte", "gt", "gte")

    fun validate(data: JSONObject) {
        require(data.optInt("schemaVersion") == 1) { "Version de scénario inconnue." }
        text(data, "name", 100)
        require(data.has("enabled")) { "État automatique manquant." }
        val triggers = data.optJSONArray("triggers")
        if (triggers != null) {
            require(triggers.length() in 1..10) { "Ajoutez entre 1 et 10 déclencheurs." }
            (0 until triggers.length()).forEach { trigger(triggers.getJSONObject(it)) }
        } else {
            trigger(data.getJSONObject("trigger"))
        }
        condition(data.getJSONObject("conditions"), 0)
        val actions = data.getJSONArray("actions")
        require(actions.length() in 1..20) { "Ajoutez entre 1 et 20 actions." }
        (0 until actions.length()).forEach { action(actions.getJSONObject(it)) }
    }

    private fun trigger(item: JSONObject) {
        when (item.getString("kind")) {
            "manual.only", "solar.check", "home.arrival" -> Unit
            "return.motion", "sensor.lux", "light.turned_on" -> text(item, "deviceId", 100)
            "device.changed" -> { text(item, "deviceId", 100); prop(item); compare(item) }
            "network.quiet_departure", "network.enter", "network.leave" -> guid(item, "networkDeviceId")
            "clock.at" -> { require(clock.matches(item.getString("time"))) { "Heure invalide : HH:mm." }
                require(item.getString("profile") in setOf("all", "weekday", "weekend")) { "Profil invalide." } }
            "sunrise", "sunset" -> require(item.optInt("offsetMinutes") in -180..180) { "Décalage solaire invalide." }
            "weather.updated", "mode.changed" -> Unit
            else -> error("Déclencheur inconnu.")
        }
    }

    private fun condition(item: JSONObject, depth: Int) {
        require(depth <= 5) { "Conditions trop imbriquées." }
        when {
            item.has("all") || item.has("any") -> {
                val group = item.optJSONArray(if (item.has("all")) "all" else "any") ?: error("Groupe de conditions invalide.")
                require(group.length() <= 20) { "Trop de conditions dans un groupe." }
                (0 until group.length()).forEach { condition(group.getJSONObject(it), depth + 1) }
            }
            item.has("not") -> condition(item.getJSONObject("not"), depth + 1)
            else -> when (item.getString("kind")) {
                "device.value" -> { text(item, "deviceId", 100); prop(item); compare(item) }
                "weather.value" -> { prop(item); compare(item) }
                "mode" -> require(item.getString("value") in setOf("home", "away", "weekday", "weekend")) { "Mode invalide." }
                "day.profile" -> require(item.getString("value") in setOf("weekday", "weekend", "away")) { "Profil invalide." }
                "network.presence" -> { guid(item, "networkDeviceId"); require(item.getString("value") in setOf("present", "absent", "uncertain")) { "Présence invalide." } }
                "session.active" -> { guid(item, "sessionId"); require(item.get("value") is Boolean) { "Valeur de séance invalide." } }
            "return.pending", "return.protected" -> guid(item, "networkDeviceId")
                "room.presence" -> guid(item, "roomId")
                "cover.sun_gain" -> { text(item, "deviceId", 100); text(item, "sensorId", 100); guid(item, "networkDeviceId") }
                "home.quiet", "sun.after" -> Unit
                "time.window" -> { require(clock.matches(item.getString("start")) && clock.matches(item.getString("end"))) { "Plage horaire invalide." } }
                else -> error("Condition inconnue.")
            }
        }
    }

    private fun action(item: JSONObject) {
        when (item.getString("kind")) {
            "home.end_return" -> guid(item, "networkDeviceId")
            "home.lights_off_except_room", "room.lights_off_elsewhere" -> guid(item, "roomId")
            "room.lights_off_for_sensor" -> text(item, "deviceId", 100)
            "wait.delay" -> {
                val seconds = when {
                    item.has("seconds") -> item.getInt("seconds")
                    item.has("minutes") -> item.getInt("minutes")
                    else -> -1
                }
                require(seconds in 1..30) { "Délai court invalide (1 à 30 secondes)." }
            }
            "light.fade_off" -> { text(item, "deviceId", 100); require(item.getInt("minutes") in 1..60) }
            "room.regulate_lux" -> {
                guid(item, "roomId"); guid(item, "sessionId"); text(item, "sensorId", 100)
                require(item.getInt("from") in 1..2000 && item.getInt("to") in 1..2000) { "Cibles en lux invalides." }
            }
            "return.finish", "return.arm", "return.consume", "return.cancel" -> guid(item, "networkDeviceId")
            "cover.open_on_return" -> { text(item, "deviceId", 100); guid(item, "networkDeviceId") }
            "cover.open_for_sun" -> { text(item, "deviceId", 100); text(item, "sensorId", 100); guid(item, "networkDeviceId") }
            "light.start_level" -> { text(item, "deviceId", 100); require(item.getInt("value") in 1..254) }
            "cover.close_unless_closed", "light.default_white" -> text(item, "deviceId", 100)
            "device.set" -> {
                text(item, "deviceId", 100); prop(item)
                val value = item.get("value")
                require(if (item.getString("property") == "color") value is JSONObject &&
                    Regex("#[0-9a-fA-F]{6}").matches(value.optString("hex")) && value.length() == 1
                    else value !is JSONObject && value !is JSONArray) { "Valeur d’action invalide." }
            }
            "room.lights", "room.shutters" -> {
                guid(item, "roomId")
                require(item.getString("state") in if (item.getString("kind") == "room.lights") setOf("ON", "OFF") else setOf("OPEN", "CLOSE")) { "État invalide." }
            }
            "session.set" -> { guid(item, "sessionId"); require(item.get("value") is Boolean) { "Valeur de séance invalide." } }
            "home.lights.off" -> Unit
            "light.wake", "light.ramp" -> {
                text(item, "deviceId", 100)
                require(item.getInt("from") in 0..254 && item.getInt("to") in 0..254 && item.getInt("minutes") in 1..120) { "Rampe invalide." }
            }
            "mode.set" -> require(item.getString("value") in setOf("home", "away", "weekday", "weekend")) { "Mode invalide." }
            "wait.event" -> {
                when (item.getString("awaitKind")) {
                    "device.changed" -> { text(item, "deviceId", 100); prop(item); compare(item) }
                    "network.enter", "network.leave" -> guid(item, "networkDeviceId")
                    "light.turned_on", "sensor.lux", "return.motion" -> text(item, "deviceId", 100)
                    else -> error("Événement d'attente inconnu.")
                }
                require(item.getInt("timeoutMinutes") in 1..1440) { "Délai d'attente invalide (1 à 1440 minutes)." }
                if (item.has("onTimeout"))
                    require(item.getString("onTimeout") in setOf("abort", "continue")) { "Comportement d'expiration invalide." }
            }
            else -> error("Action inconnue.")
        }
    }

    private fun compare(item: JSONObject) {
        val operator = item.getString("operator")
        require(operator in operators) { "Comparateur inconnu." }
        val value = item.get("value")
        require(value !is JSONObject && value !is JSONArray && (operator == "eq" || value is Number)) { "Valeur de comparaison invalide." }
    }
    private fun prop(item: JSONObject) = require(property.matches(text(item, "property", 50))) { "Propriété invalide." }
    private fun guid(item: JSONObject, key: String) = require(uuid.matches(item.getString(key))) { "Choisissez une référence valide." }
    private fun text(item: JSONObject, key: String, max: Int): String = item.getString(key).also {
        require(it.isNotBlank() && it.length <= max) { "Champ $key invalide." }
    }
}
