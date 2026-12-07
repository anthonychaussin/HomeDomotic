package fr.homedomotic.mobile.ui.energy

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.ui.Tile
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft
import org.json.JSONObject
import java.util.Locale
import kotlin.coroutines.resume
import kotlinx.coroutines.suspendCancellableCoroutine

data class PlugRank(
    val deviceId: String,
    val name: String,
    val kwh: Double,
    val euro: Double,
    val pct: Int,
    val standbyWatts: Double?,
)

@Composable
fun EnergyPlugsSection(
    controller: MobileController,
    hours: Int,
    houseKwh: Double,
    houseEuro: Double,
    linkyId: String?,
    onOpenDevice: (String) -> Unit,
) {
    var ranks by remember { mutableStateOf<List<PlugRank>>(emptyList()) }
    var note by remember { mutableStateOf<String?>(null) }
    var restKwh by remember { mutableStateOf(0.0) }
    var loading by remember { mutableStateOf(true) }

    LaunchedEffect(hours, houseKwh, linkyId) {
        loading = true
        val body = suspendCancellableCoroutine { cont ->
            controller.fetchEnergyPlugs(hours, houseKwh, linkyId) { json ->
                if (cont.isActive) cont.resume(json)
            }
        }
        val plugs = body?.optJSONArray("plugs")
        val avg = if (houseKwh > 0.001) houseEuro / houseKwh else 0.0
        val list = mutableListOf<PlugRank>()
        if (plugs != null) {
            for (i in 0 until plugs.length()) {
                val p = plugs.getJSONObject(i)
                val kwh = p.optDouble("kwh", 0.0)
                list += PlugRank(
                    deviceId = p.getString("deviceId"),
                    name = p.getString("name"),
                    kwh = kwh,
                    euro = kwh * avg,
                    pct = if (houseKwh > 0.001) ((kwh / houseKwh) * 100).toInt() else 0,
                    standbyWatts = if (p.has("standbyWatts") && !p.isNull("standbyWatts")) p.optDouble("standbyWatts") else null
                )
            }
        }
        ranks = list
        restKwh = body?.optDouble("unmeasuredKwh", 0.0) ?: 0.0
        note = body?.optString("note")?.ifBlank { null }
        loading = false
    }

    Tile {
        Text("Qui consomme ?", fontWeight = FontWeight.SemiBold, color = Gold)
        Text(
            "Prises mesurées · reste = maison − prises",
            color = Soft,
            fontSize = 13.sp,
            modifier = Modifier.padding(top = 4.dp, bottom = 8.dp)
        )
        when {
            loading -> Text("Lecture des prises…", color = Soft)
            ranks.isEmpty() -> Text("Aucune prise mesurée.", color = Soft)
            else -> {
                ranks.forEachIndexed { idx, p ->
                    Row(
                        Modifier
                            .fillMaxWidth()
                            .clickable { onOpenDevice(p.deviceId) }
                            .padding(vertical = 6.dp),
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Text("${idx + 1}. ${p.name}", modifier = Modifier.weight(1f), fontSize = 14.sp)
                        Column(horizontalAlignment = Alignment.End) {
                            Text(String.format(Locale.FRANCE, "%.2f kWh", p.kwh), fontWeight = FontWeight.SemiBold, fontSize = 13.sp)
                            Text(String.format(Locale.FRANCE, "%.2f € · %d %%", p.euro, p.pct), color = Soft, fontSize = 12.sp)
                        }
                    }
                }
                if (restKwh > 0.0005) {
                    Text(
                        String.format(Locale.FRANCE, "Reste de la maison · %.2f kWh", restKwh),
                        color = Soft,
                        fontSize = 13.sp,
                        modifier = Modifier.padding(top = 6.dp)
                    )
                }
                val standby = ranks.mapNotNull { r -> r.standbyWatts?.let { r.name to it } }
                    .filter { it.second > 0.5 }
                    .sortedByDescending { it.second }
                if (standby.isNotEmpty()) {
                    Text("Veille la nuit", fontWeight = FontWeight.SemiBold, color = Gold, modifier = Modifier.padding(top = 12.dp))
                    standby.forEach { (name, w) ->
                        Text(String.format(Locale.FRANCE, "%s · %.1f W", name, w), color = Soft, fontSize = 13.sp)
                    }
                }
                note?.let { Text(it, color = Soft, fontSize = 11.sp, modifier = Modifier.padding(top = 8.dp)) }
            }
        }
    }
}
