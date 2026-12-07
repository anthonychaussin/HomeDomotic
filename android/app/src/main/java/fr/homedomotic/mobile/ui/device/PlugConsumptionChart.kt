package fr.homedomotic.mobile.ui.device

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.Device
import fr.homedomotic.mobile.MetricHour
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.device.stateJson
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlin.coroutines.resume
import kotlin.math.max

private val HouseFill = Color(0x389A7B8C)
private val HouseStroke = Color(0x8C9A7B8C)

@Composable
fun PlugConsumptionChart(
    plug: Device,
    devices: List<Device>,
    controller: MobileController,
) {
    val stateJson = remember(plug.id, plug.state) { plug.stateJson() }
    val hasPower = stateJson.has("power") ||
        (0 until plug.capabilities.length()).any {
            plug.capabilities.optJSONObject(it)?.optString("property") == "power"
        }
    if (!hasPower) return

    var hours by remember(plug.id) { mutableIntStateOf(24) }
    var plugRows by remember(plug.id) { mutableStateOf<List<MetricHour>>(emptyList()) }
    var houseRows by remember(plug.id) { mutableStateOf<List<MetricHour>>(emptyList()) }
    var loading by remember(plug.id) { mutableStateOf(true) }

    val linkyId = remember(devices) {
        devices.firstOrNull { it.name.contains("linky", ignoreCase = true) || it.name.contains("compteur", ignoreCase = true) }?.id
            ?: devices.firstOrNull {
                val s = it.stateJson()
                s.has("apparent_power") || s.has("current_summ_delivered")
            }?.id
    }

    LaunchedEffect(plug.id, hours, linkyId) {
        loading = true
        val result = suspendCancellableCoroutine { cont ->
            controller.fetchPlugConsumption(plug.id, linkyId, hours) { plugHist, houseHist ->
                if (cont.isActive) cont.resume(plugHist to houseHist)
            }
        }
        plugRows = result.first
        houseRows = result.second
        loading = false
    }

    val plugPoints = remember(plugRows) {
        plugRows.filter { it.property == "power" && it.lastValue != null }.sortedBy { it.bucketStart }
    }
    val housePoints = remember(houseRows) {
        houseRows.filter { it.property == "apparent_power" && it.lastValue != null }.sortedBy { it.bucketStart }
    }
    val lastW = plugPoints.lastOrNull()?.lastValue

    Tile {
        Text("Consommation", fontWeight = FontWeight.SemiBold, color = Gold)
        Text(
            buildString {
                if (lastW != null) append("${"%.1f".format(lastW)} W en ce moment")
                else append("Puissance de la prise")
                if (housePoints.isNotEmpty()) append(" · fond : maison (Linky)")
            },
            color = Soft,
            fontSize = 13.sp,
            modifier = Modifier.padding(top = 4.dp, bottom = 8.dp)
        )
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(bottom = 8.dp)) {
            listOf(24 to "24 h", 168 to "7 j").forEach { (h, label) ->
                FilterChip(selected = hours == h, onClick = { hours = h }, label = { Text(label) })
            }
        }
        when {
            loading && plugPoints.size < 2 -> Text("Chargement…", color = Soft, fontSize = 13.sp)
            plugPoints.size < 2 -> Text("Pas encore assez de mesures pour tracer la courbe.", color = Soft, fontSize = 13.sp)
            else -> {
                Canvas(Modifier.fillMaxWidth().height(180.dp)) {
                    fun linePath(points: List<MetricHour>): Path {
                        val path = Path()
                        if (points.size < 2) return path
                        val minT = points.first().bucketStart.epochSecond.toFloat()
                        val maxT = max(points.last().bucketStart.epochSecond.toFloat(), minT + 1f)
                        val maxV = max(points.maxOf { it.lastValue!! }.toFloat(), 1e-3f)
                        points.forEachIndexed { i, p ->
                            val x = ((p.bucketStart.epochSecond - minT) / (maxT - minT)) * size.width
                            val y = size.height - (p.lastValue!!.toFloat() / maxV) * size.height
                            if (i == 0) path.moveTo(x, y) else path.lineTo(x, y)
                        }
                        return path
                    }
                    if (housePoints.size >= 2) {
                        val area = linePath(housePoints)
                        area.lineTo(size.width, size.height)
                        area.lineTo(0f, size.height)
                        area.close()
                        drawPath(area, HouseFill)
                        drawPath(linePath(housePoints), HouseStroke, style = Stroke(width = 2.dp.toPx(), cap = StrokeCap.Round))
                    }
                    drawPath(linePath(plugPoints), Gold, style = Stroke(width = 3.dp.toPx(), cap = StrokeCap.Round))
                }
                Row(
                    horizontalArrangement = Arrangement.spacedBy(16.dp),
                    modifier = Modifier.padding(top = 8.dp)
                ) {
                    Text("— Prise", color = Gold, fontSize = 12.sp)
                    if (housePoints.isNotEmpty()) Text("Maison", color = Soft, fontSize = 12.sp)
                }
            }
        }
    }
}
