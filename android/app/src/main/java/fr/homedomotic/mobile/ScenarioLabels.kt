package fr.homedomotic.mobile

import org.json.JSONObject

internal data class ScenarioStepView(
    val title: String,
    val detail: String
)

internal object ScenarioLabels {
    fun triggers(data: JSONObject): List<JSONObject> {
        val many = data.optJSONArray("triggers")
        if (many != null && many.length() > 0) {
            return (0 until many.length()).mapNotNull { many.optJSONObject(it) }
        }
        return listOfNotNull(data.optJSONObject("trigger"))
    }

    fun summary(data: JSONObject): String {
        val actions = data.optJSONArray("actions")?.length() ?: 0
        val triggers = triggers(data).size
        val actionPart = "$actions action${if (actions > 1) "s" else ""}"
        return if (triggers > 0) "$actionPart, $triggers déclencheur${if (triggers > 1) "s" else ""}"
        else actionPart
    }

    fun isManual(data: JSONObject): Boolean =
        triggers(data).any { it.optString("kind") == "manual.only" }

    fun triggerLabel(kind: String?): String = SharedLabels.triggerLabel(
        kind,
        when (kind) {
            "device.changed" -> "Appareil"
            "clock.at" -> "Horaire"
            "sunrise" -> "Lever du soleil"
            "sunset" -> "Coucher du soleil"
            "manual.only" -> "Manuel"
            "network.enter" -> "Arrivée"
            "network.leave" -> "Départ"
            "network.quiet_departure" -> "Départ calme"
            "home.arrival" -> "Retour"
            "home.departure" -> "Départ"
            "light.turned_on" -> "Lumière"
            "sensor.lux" -> "Lux"
            "return.motion" -> "Mouvement"
            "solar.check" -> "Solaire"
            "weather.updated" -> "Météo"
            "mode.changed" -> "Mode"
            else -> "Scénario"
        }
    )

    fun isArchived(item: ConfigDocument): Boolean {
        val name = item.data.optString("name")
        return !item.data.optBoolean("enabled", true) || name.startsWith("[archivé]")
    }

    fun deviceName(state: MobileState, id: String?): String {
        if (id.isNullOrBlank()) return "un appareil"
        return state.devices.firstOrNull { it.id == id }?.name ?: "un appareil"
    }

    fun roomName(state: MobileState, id: String?): String {
        if (id.isNullOrBlank()) return "une pièce"
        return state.config.firstOrNull { it.kind == "room" && !it.deleted && it.id == id }
            ?.data?.optString("name")?.ifBlank { null } ?: "une pièce"
    }

    fun networkName(state: MobileState, id: String?): String {
        if (id.isNullOrBlank()) return "un appareil réseau"
        return state.config.firstOrNull { it.kind == "network_device" && !it.deleted && it.id == id }
            ?.data?.optString("name")?.ifBlank { null } ?: "un appareil réseau"
    }

    fun sessionName(state: MobileState, id: String?): String {
        if (id.isNullOrBlank()) return "une séance"
        return state.config.firstOrNull { it.kind == "session" && !it.deleted && it.id == id }
            ?.data?.optString("name")?.ifBlank { null } ?: "une séance"
    }

    private fun humanValue(value: Any?): String? = when (value) {
        true -> "oui"
        false -> "non"
        "ON" -> "allumé"
        "OFF" -> "éteint"
        "OPEN" -> "ouvert"
        "CLOSE" -> "fermé"
        is Number -> value.toString()
        is String -> value.takeIf { it.length <= 24 && !it.matches(Regex("^[0-9a-f-]{20,}$", RegexOption.IGNORE_CASE)) }
        else -> null
    }

    fun triggerStep(state: MobileState, trigger: JSONObject?): ScenarioStepView {
        val kind = trigger?.optString("kind").orEmpty()
        val title = triggerLabel(kind)
        val detail = when (kind) {
            "device.changed" -> buildString {
                append(deviceName(state, trigger?.optString("deviceId")))
                when (trigger?.optString("property")) {
                    "occupancy" -> append(
                        when (trigger.opt("value")) {
                            true -> " · présence"
                            false -> " · absence"
                            else -> ""
                        }
                    )
                    else -> {
                        val property = trigger?.optString("property").orEmpty()
                        if (property.isNotBlank()) {
                            append(" · $property")
                            humanValue(trigger?.opt("value"))?.let { append(" = $it") }
                        }
                    }
                }
            }
            "clock.at" -> buildString {
                append(trigger?.optString("time").orEmpty())
                when (trigger?.optString("profile")) {
                    "weekday" -> append(" · semaine")
                    "weekend" -> append(" · week-end")
                }
            }
            "sunrise", "sunset" -> {
                val offset = trigger?.optInt("offsetMinutes") ?: 0
                if (offset != 0) "+$offset min" else "à l’heure"
            }
            "network.enter", "network.leave", "network.quiet_departure" ->
                networkName(state, trigger?.optString("networkDeviceId"))
            "light.turned_on" -> deviceName(state, trigger?.optString("deviceId"))
            "sensor.lux" -> "Luminosité · ${deviceName(state, trigger?.optString("deviceId"))}"
            "return.motion" -> "Passage · ${deviceName(state, trigger?.optString("deviceId"))}"
            "solar.check" -> "Vérification solaire"
            "manual.only" -> "Lancement manuel"
            else -> title
        }
        return ScenarioStepView(title, detail)
    }

    fun actionStep(state: MobileState, action: JSONObject): ScenarioStepView {
        val kind = action.optString("kind")
        return when (kind) {
            "device.set" -> when {
                action.optString("property") == "state" && action.opt("value") == "ON" ->
                    ScenarioStepView("Allumer", deviceName(state, action.optString("deviceId")))
                action.optString("property") == "state" && action.opt("value") == "OFF" ->
                    ScenarioStepView("Éteindre", deviceName(state, action.optString("deviceId")))
                action.optString("property") == "state" && action.opt("value") == "OPEN" ->
                    ScenarioStepView("Ouvrir", deviceName(state, action.optString("deviceId")))
                action.optString("property") == "state" && action.opt("value") == "CLOSE" ->
                    ScenarioStepView("Fermer", deviceName(state, action.optString("deviceId")))
                else -> {
                    val value = humanValue(action.opt("value"))
                    ScenarioStepView(
                        "Régler ${action.optString("property").ifBlank { "appareil" }}",
                        deviceName(state, action.optString("deviceId")) + (value?.let { " · $it" } ?: "")
                    )
                }
            }
            "room.lights" -> ScenarioStepView(
                if (action.optString("state") == "OFF") "Éteindre la pièce" else "Allumer la pièce",
                roomName(state, action.optString("roomId"))
            )
            "room.shutters" -> ScenarioStepView(
                if (action.optString("state") == "CLOSE") "Fermer les volets" else "Ouvrir les volets",
                roomName(state, action.optString("roomId"))
            )
            "home.lights.off" -> ScenarioStepView("Éteindre la maison", "Toutes les lumières")
            "home.lights_off_except_room" -> ScenarioStepView("Éteindre sauf une pièce", roomName(state, action.optString("roomId")))
            "room.lights_off_elsewhere" -> ScenarioStepView(
                "Éteindre les autres pièces",
                "Sauf " + roomName(state, action.optString("roomId"))
            )
            "room.lights_off_for_sensor" -> ScenarioStepView(
                "Éteindre si la pièce est vide",
                deviceName(state, action.optString("deviceId"))
            )
            "wait.delay" -> {
                val seconds = action.optInt("seconds").takeIf { it > 0 }
                    ?: action.optInt("minutes").takeIf { it > 0 }
                    ?: 3
                ScenarioStepView("Petite pause", "$seconds s")
            }
            "light.wake" -> ScenarioStepView(
                "Réveil lumineux",
                deviceName(state, action.optString("deviceId")) +
                    action.optInt("minutes").takeIf { it > 0 }?.let { " · $it min" }.orEmpty()
            )
            "light.ramp" -> ScenarioStepView(
                "Rampe lumineuse",
                deviceName(state, action.optString("deviceId")) +
                    action.optInt("minutes").takeIf { it > 0 }?.let { " · $it min" }.orEmpty()
            )
            "light.start_level" -> ScenarioStepView("Allumer doucement", deviceName(state, action.optString("deviceId")))
            "light.default_white" -> ScenarioStepView("Blanc solaire", deviceName(state, action.optString("deviceId")))
            "light.fade_off" -> ScenarioStepView(
                "Extinction progressive",
                deviceName(state, action.optString("deviceId")) +
                    action.optInt("minutes").takeIf { it > 0 }?.let { " · $it min" }.orEmpty()
            )
            "wait.event" -> {
                val wait = triggerStep(
                    state,
                    JSONObject()
                        .put("kind", action.optString("awaitKind"))
                        .put("deviceId", action.optString("deviceId"))
                        .put("property", action.optString("property"))
                        .put("value", action.opt("value") ?: JSONObject.NULL)
                        .put("networkDeviceId", action.optString("networkDeviceId"))
                )
                val timeout = action.optInt("timeoutMinutes").takeIf { it > 0 }?.let { " · max $it min" }.orEmpty()
                val abort = if (action.optString("onTimeout") == "continue") " · sinon continuer" else " · sinon arrêter"
                ScenarioStepView("Attendre · ${wait.title}", wait.detail + timeout + abort)
            }
            "return.arm" -> ScenarioStepView(
                "Mémoriser l’arrivée",
                "Parcours retour · ${networkName(state, action.optString("networkDeviceId"))}"
            )
            "return.consume" -> ScenarioStepView("Enregistrer le passage", "Suite du parcours retour")
            "return.finish" -> ScenarioStepView("Clôturer le parcours", "Après arrivée du PC")
            "return.cancel" -> ScenarioStepView(
                "Annuler le parcours retour",
                networkName(state, action.optString("networkDeviceId"))
            )
            "cover.open_on_return" -> ScenarioStepView("Ouvrir si retour en cours", deviceName(state, action.optString("deviceId")))
            "cover.open_for_sun" -> ScenarioStepView("Ouvrir pour le jour", deviceName(state, action.optString("deviceId")))
            "cover.close_unless_closed" -> ScenarioStepView("Fermer si encore ouvert", deviceName(state, action.optString("deviceId")))
            "session.set" -> ScenarioStepView(
                if (action.opt("value") == false) "Fin de séance" else "Début de séance",
                sessionName(state, action.optString("sessionId"))
            )
            "mode.set" -> ScenarioStepView("Changer de mode", action.optString("value"))
            "room.regulate_lux" -> ScenarioStepView("Réguler la luminosité", roomName(state, action.optString("roomId")))
            "home.end_return" -> ScenarioStepView(
                "Clore le parcours retour",
                networkName(state, action.optString("networkDeviceId"))
            )
            else -> ScenarioStepView("Action", kind.substringAfterLast('.').ifBlank { "étape" })
        }
    }
}
