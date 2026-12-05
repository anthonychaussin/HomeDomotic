package fr.homedomotic.mobile

/** Lecture Tempo (mode standard Linky) alignée sur le domaine serveur. */
object TempoTariff {
    const val Bleu = "Bleu"
    const val Blanc = "Blanc"
    const val Rouge = "Rouge"
    const val Creuses = "Creuses"
    const val Pleines = "Pleines"

    /** Abonnement mensuel TTC Tempo (grille Anthony, 6 kVA). */
    const val defaultSubscriptionMonthly = 15.80

    private const val monthDays = 30.436875

    /** Prix TTC €/kWh Tempo (grille Anthony, août 2026). */
    val defaultPrices = mapOf(
        "bleuHc" to 0.1356,
        "bleuHp" to 0.1654,
        "blancHc" to 0.1536,
        "blancHp" to 0.1921,
        "rougeHc" to 0.1615,
        "rougeHp" to 0.7295
    )

    data class Register(val tier: Int, val color: String, val period: String, val priceKey: String)

    val registers = listOf(
        Register(1, Bleu, Creuses, "bleuHc"),
        Register(2, Bleu, Pleines, "bleuHp"),
        Register(3, Blanc, Creuses, "blancHc"),
        Register(4, Blanc, Pleines, "blancHp"),
        Register(5, Rouge, Creuses, "rougeHc"),
        Register(6, Rouge, Pleines, "rougeHp")
    )

    fun colorFromCode(code: String?): String? {
        if (code.isNullOrBlank()) return null
        val t = code.trim().uppercase()
        if (t in setOf("----", "-", "NULL", "UNKNOWN")) return null
        if (t.contains("ROUG") || t.contains("RED") || t.endsWith("JR")) return Rouge
        if (t.contains("BLAN") || t.contains("WHIT") || t.endsWith("JW")) return Blanc
        if (t.contains("BLEU") || t.contains("BLUE") || t.endsWith("JB")) return Bleu
        return null
    }

    fun periodFromCode(code: String?): String? {
        if (code.isNullOrBlank()) return null
        val t = code.trim().uppercase()
        if (t.startsWith("HC") || t.contains("CREUSE")) return Creuses
        if (t.startsWith("HP") || t.contains("PLEINE")) return Pleines
        return null
    }

    fun todayColor(currentPrice: String?, tariffPeriod: String?, activeRegister: String?) =
        colorFromCode(currentPrice) ?: colorFromCode(tariffPeriod) ?: colorFromCode(activeRegister)

    fun resolvePrices(configured: Map<String, Double>?): Map<String, Double> {
        val map = defaultPrices.toMutableMap()
        configured?.forEach { (key, value) ->
            if (key in map && value in 0.0..10.0) map[key] = value
        }
        return map
    }

    fun resolveSubscription(configured: Double?): Double =
        if (configured != null && configured in 0.0..200.0) configured else defaultSubscriptionMonthly

    fun subscriptionProrata(monthlyEuros: Double, periodDays: Double): Double {
        if (!monthlyEuros.isFinite() || monthlyEuros < 0 || !periodDays.isFinite() || periodDays <= 0) return 0.0
        return monthlyEuros * (periodDays / monthDays)
    }
}
