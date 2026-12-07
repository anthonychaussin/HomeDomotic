package fr.homedomotic.mobile

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.ui.theme.Soft
import org.json.JSONArray
import org.json.JSONObject

@Composable
fun LiveRunPanel(progress: JSONObject, onDismiss: () -> Unit) {
    val steps = progress.optJSONArray("steps") ?: JSONArray()
    val status = progress.optString("status")
    val statusLabel = when (status) {
        "pending" -> "en attente"
        "running" -> "en cours"
        "waiting" -> "pause"
        "done" -> "terminé"
        "failed" -> "échec"
        "aborted" -> "interrompu"
        else -> status
    }
    Surface(shape = RoundedCornerShape(18.dp), color = androidx.compose.ui.graphics.Color(0xFF293544), modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Column(Modifier.weight(1f)) {
                    Text(progress.optString("scenarioName", "Scénario"), fontWeight = FontWeight.SemiBold)
                    Text("Déroulement · $statusLabel", color = Soft, fontSize = 13.sp)
                }
                TextButton(onClick = onDismiss) { Text("Fermer") }
            }
            (0 until steps.length()).forEach { i ->
                val step = steps.optJSONObject(i) ?: return@forEach
                val stepStatus = when (step.optString("status")) {
                    "pending" -> "en attente"
                    "running" -> "en cours"
                    "waiting" -> "pause"
                    "done" -> "fait"
                    "skipped" -> "ignorée"
                    "failed" -> "échec"
                    else -> step.optString("status")
                }
                val waitUntil = step.optString("waitUntil", null)
                val countdown = rememberCountdown(waitUntil)
                Column {
                    Text(
                        "${i + 1}. ${step.optString("label")} ($stepStatus${countdown?.let { " · ${it}s" } ?: ""})",
                        fontSize = 14.sp
                    )
                    val reason = step.optString("reason")
                    if (reason.isNotBlank()) Text(reason, color = Soft, fontSize = 12.sp)
                }
            }
        }
    }
}

@Composable
private fun rememberCountdown(waitUntil: String?): Int? {
    if (waitUntil.isNullOrBlank()) return null
    var left by remember(waitUntil) { mutableStateOf<Int?>(null) }
    LaunchedEffect(waitUntil) {
        while (true) {
            val ms = runCatching {
                java.time.Instant.parse(waitUntil).toEpochMilli() - System.currentTimeMillis()
            }.getOrDefault(0L)
            left = maxOf(0, ((ms + 999) / 1000).toInt())
            if (ms <= 0) break
            kotlinx.coroutines.delay(250)
        }
    }
    return left
}
