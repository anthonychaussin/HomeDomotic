package fr.homedomotic.mobile.ui.energy

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.LinkyPoint
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.TempoTariff
import fr.homedomotic.mobile.device.stateJson
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft
import java.time.LocalDate
import java.time.YearMonth
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.max

private val zone: ZoneId = ZoneId.of("Europe/Berlin")
private val fr = Locale.FRANCE

private data class RegPaint(val tier: Int, val color: Color)
private val paints = listOf(
    RegPaint(1, Color(0xFF6AA3E0)),
    RegPaint(2, Color(0xFF3D6FAD)),
    RegPaint(3, Color(0xFFE8E0D0)),
    RegPaint(4, Color(0xFFC4B8A0)),
    RegPaint(5, Color(0xFFE09090)),
    RegPaint(6, Color(0xFFB84A4A))
)

@Composable
fun EnergyScreen(
    state: MobileState,
    controller: MobileController,
    onOpenDevice: (String) -> Unit = {},
) {
    val meters = state.devices.filter { d ->
        val s = d.stateJson()
        s.has("current_summ_delivered") || s.keys().asSequence().any { it.matches(Regex("current_tier\\d+_summ_delivered")) }
    }
    val meter = meters.firstOrNull()
    var scale by remember { mutableStateOf("hour") }
    var unitEuro by remember { mutableStateOf(false) }
    var cursor by remember { mutableStateOf(LocalDate.now(zone)) }
    var detailsOpen by remember { mutableStateOf(false) }

    Heading("Énergie", null)
    if (meter == null) {
        Tile { Text("Aucun compteur Linky trouvé.", color = Soft) }
        return
    }
    if (state.source != "Pi local") {
        Tile { Text("Rejoignez le Wi‑Fi du foyer.", color = Soft) }
    }
    val loadDays = when (scale) {
        "month" -> 400
        "day" -> max(cursor.lengthOfMonth(), 40)
        else -> 3
    }
    LaunchedEffect(meter.id, state.source, scale, cursor) {
        if (state.source != "Pi local") return@LaunchedEffect
        controller.loadEnergy(meter.id, loadDays, false, scale)
    }

    val live = meter.stateJson()
    val prices = TempoTariff.defaultPrices
    val todayColor = TempoTariff.todayColor(
        live.optString("current_price"),
        live.optString("tariff_period"),
        live.optString("active_register_tier_delivered")
    )
    val tomColor = TempoTariff.colorFromCode(live.optString("tomorrow_color").ifBlank { null })
    val points = state.energyPoints
    val bars = buildBars(points, scale, cursor, prices)
    val totalK = bars.sumOf { it.kwh }
    val totalE = bars.sumOf { it.euro }

    Tile {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            Column(Modifier.weight(1f)) {
                Text("Aujourd’hui", color = Soft, fontSize = 12.sp)
                Text(todayColor ?: "—", fontWeight = FontWeight.Bold, fontSize = 22.sp, color = tempoTint(todayColor))
            }
            Column(Modifier.weight(1f)) {
                Text("Demain", color = Soft, fontSize = 12.sp)
                Text(tomColor ?: "—", fontWeight = FontWeight.Bold, fontSize = 22.sp, color = tempoTint(tomColor))
            }
        }
    }

    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        listOf("hour" to "Heure", "day" to "Jour", "month" to "Mois").forEach { (id, label) ->
            FilterChip(selected = scale == id, onClick = { scale = id }, label = { Text(label) })
        }
    }
    Row(
        Modifier.fillMaxWidth(),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween
    ) {
        TextButton(onClick = {
            cursor = when (scale) {
                "hour" -> cursor.minusDays(1)
                "day" -> cursor.minusMonths(1)
                else -> cursor.minusYears(1)
            }
        }) { Text("<", fontSize = 22.sp) }
        Text(periodLabel(scale, cursor), fontWeight = FontWeight.SemiBold)
        TextButton(onClick = {
            val next = when (scale) {
                "hour" -> cursor.plusDays(1)
                "day" -> cursor.plusMonths(1)
                else -> cursor.plusYears(1)
            }
            if (!next.isAfter(LocalDate.now(zone))) cursor = next
        }) { Text(">", fontSize = 22.sp) }
    }
    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        FilterChip(selected = !unitEuro, onClick = { unitEuro = false }, label = { Text("kWh") })
        FilterChip(selected = unitEuro, onClick = { unitEuro = true }, label = { Text("€") })
    }
    Text(
        text = "${fmt(totalK)} kWh · ${euro(totalE)}",
        fontSize = 24.sp,
        fontWeight = FontWeight.Bold,
        modifier = Modifier.padding(vertical = 8.dp)
    )
    Tile {
        val maxV = max(bars.maxOfOrNull { if (unitEuro) it.euro else it.kwh } ?: 0.0, 0.001)
        Canvas(Modifier.fillMaxWidth().height(220.dp)) {
            val padL = 8f
            val padB = 28f
            val plotW = size.width - padL
            val plotH = size.height - padB
            val gap = if (bars.size > 20) 2f else 4f
            val barW = max(2f, (plotW - gap * (bars.size + 1)) / bars.size)
            bars.forEachIndexed { i, bar ->
                val x = padL + gap + i * (barW + gap)
                var y = plotH
                for (p in paints) {
                    val priceKey = TempoTariff.registers.first { it.tier == p.tier }.priceKey
                    val valSeg = if (unitEuro) (bar.mix[p.tier] ?: 0.0) * (prices[priceKey] ?: 0.0)
                    else bar.mix[p.tier] ?: 0.0
                    if (valSeg <= 0) continue
                    val h = ((valSeg / maxV) * plotH).toFloat()
                    y -= h
                    drawRect(p.color, topLeft = Offset(x, y), size = Size(barW, max(h, 0.5f)))
                }
            }
        }
        Text("Bleu / Blanc / Rouge · creuses plus claires", color = Soft, fontSize = 12.sp)
    }
    Text(
        text = if (detailsOpen) "Masquer les détails" else "Détails",
        color = Gold,
        modifier = Modifier.clickable { detailsOpen = !detailsOpen }.padding(vertical = 8.dp)
    )
    if (detailsOpen) {
        Tile {
            TempoTariff.registers.forEach { reg ->
                val key = "current_tier${reg.tier}_summ_delivered"
                val rows = points.filter { it.property == key }.sortedBy { it.start }
                if (rows.isEmpty()) return@forEach
                Text(
                    "${reg.color} · ${reg.period}  ${fmt(rows.first().first)} → ${fmt(rows.last().last)}",
                    fontSize = 13.sp,
                    color = Soft
                )
            }
        }
    }

    val plugHours = when (scale) {
        "hour" -> 36
        "day" -> max(cursor.lengthOfMonth() * 24 + 24, 48)
        else -> 400 * 24
    }.coerceAtMost(8760)
    EnergyPlugsSection(
        controller = controller,
        hours = plugHours,
        houseKwh = totalK,
        houseEuro = totalE,
        linkyId = meter.id,
        onOpenDevice = onOpenDevice,
    )
}

private data class Bar(val label: String, val mix: Map<Int, Double>, val kwh: Double, val euro: Double)

private fun buildBars(
    points: List<LinkyPoint>,
    scale: String,
    cursor: LocalDate,
    prices: Map<String, Double>
): List<Bar> {
    fun hourMix(day: LocalDate, hour: Int): Map<Int, Double> {
        val start = day.atTime(hour, 0).atZone(zone).toInstant()
        return TempoTariff.registers.associate { reg ->
            val key = "current_tier${reg.tier}_summ_delivered"
            val rows = points.filter {
                it.property == key && it.hour.toEpochMilli() == start.toEpochMilli()
            }
            val d = rows.firstOrNull()?.let { it.last - it.first } ?: 0.0
            reg.tier to if (d.isFinite() && d >= 0 && d < 50) d else 0.0
        }
    }
    fun dayMix(day: LocalDate): Map<Int, Double> {
        val acc = mutableMapOf<Int, Double>()
        TempoTariff.registers.forEach { acc[it.tier] = 0.0 }
        for (h in 0..23) {
            hourMix(day, h).forEach { (t, v) -> acc[t] = (acc[t] ?: 0.0) + v }
        }
        return acc
    }
    fun monthMix(ym: YearMonth): Map<Int, Double> {
        val acc = mutableMapOf<Int, Double>()
        TempoTariff.registers.forEach { acc[it.tier] = 0.0 }
        for (d in 1..ym.lengthOfMonth()) {
            dayMix(ym.atDay(d)).forEach { (t, v) -> acc[t] = (acc[t] ?: 0.0) + v }
        }
        return acc
    }
    fun toBar(label: String, mix: Map<Int, Double>): Bar {
        val k = mix.values.sum()
        val e = TempoTariff.registers.sumOf { (mix[it.tier] ?: 0.0) * (prices[it.priceKey] ?: 0.0) }
        return Bar(label, mix, k, e)
    }
    return when (scale) {
        "hour" -> (0..23).map { h -> toBar("%02d".format(h), hourMix(cursor, h)) }
        "day" -> {
            val ym = YearMonth.from(cursor)
            (1..ym.lengthOfMonth()).map { d -> toBar(d.toString(), dayMix(ym.atDay(d))) }
        }
        else -> (1..12).map { m ->
            val ym = YearMonth.of(cursor.year, m)
            toBar(ym.format(DateTimeFormatter.ofPattern("MMM", fr)), monthMix(ym))
        }
    }
}

private fun periodLabel(scale: String, cursor: LocalDate): String = when (scale) {
    "hour" -> cursor.format(DateTimeFormatter.ofPattern("EEEE d MMMM", fr))
    "day" -> cursor.format(DateTimeFormatter.ofPattern("MMMM yyyy", fr))
    else -> cursor.year.toString()
}

private fun tempoTint(color: String?): Color = when (color) {
    TempoTariff.Bleu -> Color(0xFF9EC5F5)
    TempoTariff.Blanc -> Color(0xFFF3EBE0)
    TempoTariff.Rouge -> Color(0xFFF2A8A8)
    else -> Soft
}

private fun fmt(n: Double?) = if (n == null || !n.isFinite()) "—" else String.format(fr, "%.2f", n)
private fun euro(n: Double?) = if (n == null || !n.isFinite()) "—" else String.format(fr, "%.2f €", n)
