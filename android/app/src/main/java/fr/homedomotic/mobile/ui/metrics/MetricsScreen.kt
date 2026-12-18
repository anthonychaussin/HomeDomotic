package fr.homedomotic.mobile.ui.metrics

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.ClimatePolicy
import fr.homedomotic.mobile.MetricHour
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.device.stateJson
import fr.homedomotic.mobile.ui.Heading
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.plan.SelectionMenu
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Mint
import fr.homedomotic.mobile.ui.theme.Soft
import fr.homedomotic.mobile.ui.theme.SurfaceHigh
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import kotlin.math.abs

/** Catégorie principale d'un appareil pour l'écran Mesures (null = rien à tracer). */
private fun metricCategory(s: org.json.JSONObject): String? = when {
    s.has("temperature") || s.has("humidity") -> "climate"
    s.has("occupancy") || s.has("presence") -> "presence"
    s.has("power") || s.has("energy") || s.has("current_summ_delivered") || s.has("apparent_power") ||
        s.has("rms_current") || s.keys().asSequence().any { it.startsWith("current_tier") && it.endsWith("_summ_delivered") } -> "energy"
    s.has("illuminance") -> "presence"
    else -> null
}

@Composable
fun MetricsScreen(state: MobileState, controller: MobileController) {
    val all = state.devices.filter { metricCategory(it.stateJson()) != null }
    // Par défaut : la température. L'électricité et la présence sont dans leurs propres catégories.
    var category by remember {
        mutableStateOf(
            state.devices.firstOrNull { it.id == state.metricDevice }?.let { metricCategory(it.stateJson()) } ?: "climate"
        )
    }
    val sensors = all.filter { metricCategory(it.stateJson()) == category }.sortedBy { it.name.lowercase() }
    var deviceId by remember(sensors) {
        mutableStateOf(state.metricDevice?.takeIf { id -> sensors.any { it.id == id } } ?: sensors.firstOrNull()?.id)
    }
    var range by remember { mutableIntStateOf(24) }
    val selectedDevice = sensors.firstOrNull { it.id == deviceId }
    val availableProperties = remember(selectedDevice?.id, selectedDevice?.state, category) {
        val s = selectedDevice?.stateJson() ?: return@remember emptyList()
        val preferred = when (category) {
            "climate" -> listOf("temperature", "humidity", "illuminance")
            "presence" -> listOf("occupancy", "presence", "illuminance")
            else -> listOf("power", "energy", "current_summ_delivered", "apparent_power", "rms_current")
        }
        if (category != "energy") return@remember preferred.filter { s.has(it) }
        val tiers = s.keys().asSequence()
            .filter { it.startsWith("current_tier") && it.endsWith("_summ_delivered") }
            .sorted()
            .toList()
        (preferred + tiers).filter { s.has(it) }
    }
    var property by remember(availableProperties) {
        mutableStateOf(availableProperties.firstOrNull() ?: "temperature")
    }
    LaunchedEffect(availableProperties) {
        if (availableProperties.isNotEmpty() && property !in availableProperties) {
            property = availableProperties.first()
        }
    }
    Heading("Mesures", "Température, humidité, présence et électricité")
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        listOf("climate" to "Température", "presence" to "Présence", "energy" to "Électricité").forEach { (key, label) ->
            if (all.any { metricCategory(it.stateJson()) == key })
                FilterChip(selected = category == key, onClick = { category = key }, label = { Text(label) })
        }
    }
    if (sensors.isEmpty()) {
        Tile { Text("Aucun capteur de mesure disponible.", color = Soft) }
        return
    }
    SelectionMenu("Capteur", sensors, deviceId, { it.name }, { it.id }) { deviceId = it }
    LaunchedEffect(deviceId, range) {
        sensors.firstOrNull { it.id == deviceId }?.let { controller.loadMetrics(it, range) }
    }
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        listOf(24 to "24 h", 168 to "7 j", 720 to "30 j").forEach { (hours, title) ->
            FilterChip(selected = range == hours, onClick = { range = hours }, label = { Text(title) })
        }
    }
    if (availableProperties.size > 1) Row(
        Modifier.horizontalScroll(rememberScrollState()),
        horizontalArrangement = Arrangement.spacedBy(8.dp)
    ) {
        availableProperties.forEach { key ->
            val label = when (key) {
                "temperature" -> "Température"
                "humidity" -> "Humidité"
                "illuminance" -> "Luminosité"
                "occupancy", "presence" -> "Présence"
                "power" -> "Puissance"
                "energy" -> "Énergie"
                "current_summ_delivered" -> "Index"
                "apparent_power" -> "VA"
                "rms_current" -> "Courant"
                else -> key.removePrefix("current_tier").removeSuffix("_summ_delivered").let { "Index $it" }
            }
            FilterChip(selected = property == key, onClick = { property = key }, label = { Text(label) })
        }
    }
    val rows = if (state.metricDevice == deviceId && state.metricRange == range)
        state.metricHours.filter { it.property == property }
            .filter { row ->
                if (property != "temperature" && property != "humidity") true
                else !ClimatePolicy.ignoresTemperatureHumidity(
                    state.config,
                    deviceId ?: "",
                    row.bucketStart.toEpochMilli()
                )
            }
            .sortedBy { it.bucketStart } else emptyList()
    val roomId = state.config.firstOrNull {
        it.kind == "assignment" && !it.deleted && it.data.optString("deviceId") == deviceId
    }?.data?.optString("roomId")
    val room = state.config.firstOrNull { it.kind == "room" && !it.deleted && it.id == roomId }
    val defaultRange = when (room?.data?.optString("name")) {
        "Séjour-cuisine" -> 18.0 to 21.0
        "Chambre" -> 16.0 to 19.0
        "Salle de bains" -> 20.0 to 23.0
        "Entrée" -> 16.0 to 20.0
        else -> null
    }
    val custom = room?.data?.optJSONObject("comfort")?.optJSONObject(property)
    val comfort = if (property == "illuminance") null else if (custom != null) custom.optDouble("min") to custom.optDouble("max")
    else if (property == "humidity" && room != null && room.data.optString("name") != "Terrasse") 30.0 to 50.0
    else if (property == "temperature") defaultRange else null
    Tile {
        val unit = when (property) {
            "illuminance" -> "lx"
            "temperature" -> "°C"
            "humidity" -> "%"
            "power", "apparent_power" -> "W"
            "energy", "current_summ_delivered" -> "kWh"
            "rms_current" -> "A"
            else -> if (property.endsWith("_summ_delivered")) "kWh" else ""
        }
        val title = when (property) {
            "illuminance" -> "Luminosité ambiante"
            "temperature" -> "Température"
            "humidity" -> "Humidité"
            "occupancy", "presence" -> "Présence"
            "power" -> "Puissance"
            "energy" -> "Énergie"
            "current_summ_delivered" -> "Index total"
            "apparent_power" -> "Puissance apparente"
            "rms_current" -> "Courant"
            else -> property
        }
        Text("$title · $unit", fontSize = 19.sp, fontWeight = FontWeight.SemiBold)
        if (rows.isEmpty()) Text("Aucun relevé sur cette période.", color = Soft)
        else MetricChart(rows, range, unit, comfort)
        if (comfort != null) {
            Text(
                "Bleu : sous ${comfort.first} · Vert : ${comfort.first}–${comfort.second} · Ambre : au-dessus de ${comfort.second} ${if (property == "temperature") "°C" else "%"}",
                color = Soft,
                fontSize = 12.sp
            )
        } else if (property != "illuminance") Text("Aucune plage recommandée pour cette pièce.", color = Soft, fontSize = 12.sp)
    }
    if (room != null && property != "illuminance") {
        var minText by remember(room.id, property, comfort) { mutableStateOf(comfort?.first?.toString() ?: "") }
        var maxText by remember(room.id, property, comfort) { mutableStateOf(comfort?.second?.toString() ?: "") }
        Tile {
            Text("Plage de confort · ${room.data.optString("name")}", fontWeight = FontWeight.SemiBold)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(minText, { minText = it }, label = { Text("Minimum") }, modifier = Modifier.weight(1f))
                OutlinedTextField(maxText, { maxText = it }, label = { Text("Maximum") }, modifier = Modifier.weight(1f))
            }
            val min = minText.replace(',', '.').toDoubleOrNull()
            val max = maxText.replace(',', '.').toDoubleOrNull()
            Button(
                onClick = { controller.saveComfort(room, property, min!!, max!!) },
                enabled = min != null && max != null && min < max
            ) { Text("Enregistrer") }
        }
    }
}

@Composable
private fun MetricChart(rows: List<MetricHour>, hours: Int, unit: String, comfort: Pair<Double, Double>?) {
    var selected by remember(rows) { mutableStateOf<MetricHour?>(null) }
    val values = rows.mapNotNull { it.lastValue }
    if (values.isEmpty()) {
        Text("Aucune valeur numérique à afficher.", color = Soft)
        return
    }
    val zone = ZoneId.of("Europe/Berlin")
    val tickFormatter = DateTimeFormatter.ofPattern(if (hours <= 48) "EEE HH:mm" else "dd/MM HH'h'").withZone(zone)
    val tipFormatter = DateTimeFormatter.ofPattern("EEEE d MMMM · HH:mm").withZone(zone)
    val low = (rows.mapNotNull { it.minValue } + values + listOfNotNull(comfort?.first)).minOrNull() ?: 0.0
    val high = (rows.mapNotNull { it.maxValue } + values + listOfNotNull(comfort?.second)).maxOrNull() ?: 1.0
    val span = (high - low).coerceAtLeast(0.5)
    val upper = high + span * 0.1
    val lower = low - span * 0.1
    val end = java.time.Instant.now().epochSecond.toDouble()
    val start = end - hours * 3600.0
    val axisTicks = remember(hours, start, end) {
        val count = when {
            hours <= 24 -> 4
            hours <= 168 -> 6
            else -> 5
        }
        (0..count).map { i -> start + (end - start) * i / count }
    }
    Text("${"%.1f".format(high)} $unit", color = Soft, fontSize = 12.sp)
    Canvas(
        Modifier
            .fillMaxWidth()
            .height(230.dp)
            .pointerInput(rows) {
                detectTapGestures { tap ->
                    val time = start + tap.x / size.width * (end - start)
                    selected = rows.filter { it.lastValue != null }.minByOrNull { abs(it.bucketStart.epochSecond - time) }
                }
            }
    ) {
        val axisBand = 28.dp.toPx()
        val chartHeight = size.height - axisBand
        if (comfort != null) {
            val yLow = ((upper - comfort.first) / (upper - lower) * chartHeight).toFloat().coerceIn(0f, chartHeight)
            val yHigh = ((upper - comfort.second) / (upper - lower) * chartHeight).toFloat().coerceIn(0f, chartHeight)
            drawRect(Color(0x3364B5ED), topLeft = Offset(0f, yLow), size = androidx.compose.ui.geometry.Size(size.width, chartHeight - yLow))
            drawRect(Color(0x337ADBCB), topLeft = Offset(0f, yHigh), size = androidx.compose.ui.geometry.Size(size.width, yLow - yHigh))
            drawRect(Color(0x44F2C27A), size = androidx.compose.ui.geometry.Size(size.width, yHigh))
        }
        for (fraction in listOf(0.25f, 0.5f, 0.75f))
            drawLine(SurfaceHigh, Offset(0f, chartHeight * fraction), Offset(size.width, chartHeight * fraction), 1.dp.toPx())
        var previous: MetricHour? = null
        rows.forEach { row ->
            val value = row.lastValue ?: return@forEach
            val x = ((row.bucketStart.epochSecond - start) / (end - start) * size.width).toFloat()
            val y = ((upper - value) / (upper - lower) * chartHeight).toFloat()
            val prior = previous
            if (prior?.lastValue != null && row.bucketStart.epochSecond - prior.bucketStart.epochSecond <= 5400) {
                val px = ((prior.bucketStart.epochSecond - start) / (end - start) * size.width).toFloat()
                val py = ((upper - prior.lastValue) / (upper - lower) * chartHeight).toFloat()
                drawLine(Mint, Offset(px, py), Offset(x, y), 2.5.dp.toPx(), cap = StrokeCap.Round)
            }
            val active = selected?.bucketStart == row.bucketStart
            drawCircle(if (active) Gold else Mint, if (active) 4.dp.toPx() else 2.5.dp.toPx(), Offset(x, y))
            previous = row
        }
        drawLine(SurfaceHigh, Offset(0f, chartHeight), Offset(size.width, chartHeight), 1.5.dp.toPx())
        val labelPaint = android.graphics.Paint().apply {
            color = android.graphics.Color.parseColor("#B8C6D2")
            textSize = 11.sp.toPx()
            isAntiAlias = true
        }
        axisTicks.forEach { epoch ->
            val x = ((epoch - start) / (end - start) * size.width).toFloat()
            drawLine(SurfaceHigh, Offset(x, chartHeight), Offset(x, chartHeight + 4.dp.toPx()), 1.dp.toPx())
            val label = tickFormatter.format(java.time.Instant.ofEpochSecond(epoch.toLong()))
            val textWidth = labelPaint.measureText(label)
            val tx = (x - textWidth / 2f).coerceIn(0f, size.width - textWidth)
            drawContext.canvas.nativeCanvas.drawText(label, tx, size.height - 6.dp.toPx(), labelPaint)
        }
    }
    Text("${"%.1f".format(low)} $unit", color = Soft, fontSize = 12.sp)
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        Text(tickFormatter.format(java.time.Instant.ofEpochSecond(start.toLong())), color = Soft, fontSize = 11.sp)
        Text("Europe/Berlin", color = Soft, fontSize = 11.sp)
        Text(tickFormatter.format(java.time.Instant.ofEpochSecond(end.toLong())), color = Soft, fontSize = 11.sp)
    }
    selected?.let {
        Column(Modifier.padding(top = 4.dp)) {
            Text(tipFormatter.format(it.bucketStart), color = Gold, fontWeight = FontWeight.SemiBold)
            Text("${it.lastValue} $unit", color = Gold)
        }
    } ?: Text("Touchez un point pour voir le jour et l’heure.", color = Soft, fontSize = 12.sp)
}
