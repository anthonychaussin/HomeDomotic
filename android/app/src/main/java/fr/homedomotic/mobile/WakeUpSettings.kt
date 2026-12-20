package fr.homedomotic.mobile

import org.json.JSONObject

/** Réglages du réveil (config « settings », clé wakeUp) : mêmes valeurs par défaut que WakeUpSettings côté Pi. */
data class WakeUpSettings(val from: String = "05:00", val to: String = "18:00", val minNightMinutes: Int = 120) {
    /** Message d'erreur, ou null si les réglages sont valides. */
    fun error(): String? = when {
        !time.matches(from) || !time.matches(to) -> "Heure attendue au format HH:mm, par exemple 05:00."
        from >= to -> "L’heure de début doit précéder l’heure de fin."
        minNightMinutes !in 0..720 -> "Délai hors plage (0 à 12 h)."
        else -> null
    }

    fun toJson(): JSONObject = JSONObject().put("from", from).put("to", to).put("minNightMinutes", minNightMinutes)

    companion object {
        private val time = Regex("([01][0-9]|2[0-3]):[0-5][0-9]")
        val delays = listOf(0, 30, 60, 90, 120, 180, 240, 360)

        fun of(config: List<ConfigDocument>): WakeUpSettings {
            val wake = config.firstOrNull { it.kind == "settings" && !it.deleted }?.data?.optJSONObject("wakeUp")
                ?: return WakeUpSettings()
            val default = WakeUpSettings()
            return WakeUpSettings(
                wake.optString("from", default.from), wake.optString("to", default.to),
                wake.optInt("minNightMinutes", default.minNightMinutes)
            )
        }

        fun delayLabel(minutes: Int): String = when {
            minutes == 0 -> "Aucun"
            minutes < 60 -> "$minutes min"
            minutes % 60 == 0 -> "${minutes / 60} h"
            else -> "${minutes / 60} h ${(minutes % 60).toString().padStart(2, '0')}"
        }
    }
}
