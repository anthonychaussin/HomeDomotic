package fr.homedomotic.mobile.ui.mode

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.BeachAccess
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.DirectionsWalk
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.HomeModes
import fr.homedomotic.mobile.MobileController
import fr.homedomotic.mobile.MobileState
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Ink
import fr.homedomotic.mobile.ui.theme.Mint
import fr.homedomotic.mobile.ui.theme.Soft
import fr.homedomotic.mobile.ui.theme.Surface as SurfaceColor
import fr.homedomotic.mobile.ui.theme.SurfaceHigh
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import java.util.Locale

fun modeIcon(value: String): ImageVector = when (value) {
    "away" -> Icons.Rounded.DirectionsWalk
    "vacation" -> Icons.Rounded.BeachAccess
    else -> Icons.Rounded.Home
}

fun modeColor(value: String): Color = when (value) {
    "away" -> Gold
    "vacation" -> Color(0xFF9DB7FF)
    else -> Mint
}

private fun modeHelp(value: String) = when (value) {
    "away" -> "La maison sait que personne n’est là : pas d’ouverture auto des volets au retour, lumières éteintes."
    "vacation" -> "Pause complète : la détection de pièce et les scénarios automatiques sont suspendus."
    else -> "Fonctionnement normal : présence, lumières et scénarios automatiques actifs."
}

/** Bandeau compact du mode courant (Accueil). */
@Composable
fun ModeBanner(state: MobileState, onClick: () -> Unit) {
    val mode = HomeModes.current(state.config)
    val color = modeColor(mode)
    Surface(
        onClick = onClick,
        color = SurfaceHigh,
        shape = RoundedCornerShape(18.dp),
        border = BorderStroke(1.dp, color.copy(alpha = 0.6f)),
        modifier = Modifier.fillMaxWidth()
    ) {
        Row(Modifier.padding(horizontal = 14.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(modeIcon(mode), contentDescription = null, tint = color, modifier = Modifier.size(26.dp))
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text("Mode ${HomeModes.label(mode)}", fontWeight = FontWeight.Bold, fontSize = 17.sp, color = color)
                Text("Toucher pour changer", color = Soft, fontSize = 12.sp)
            }
            Text("›", color = Soft, fontSize = 24.sp)
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ModeSheet(state: MobileState, controller: MobileController, onDismiss: () -> Unit) {
    val current = HomeModes.current(state.config)
    val offline = state.source == "Hors ligne"
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
        containerColor = SurfaceColor
    ) {
        Column(
            Modifier
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 18.dp)
                .navigationBarsPadding(),
            verticalArrangement = Arrangement.spacedBy(12.dp)
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("Mode de la maison", fontSize = 21.sp, fontWeight = FontWeight.Bold, modifier = Modifier.weight(1f))
                IconButton(onClick = onDismiss) { Icon(Icons.Rounded.Close, contentDescription = "Fermer") }
            }
            if (offline) Text("Hors ligne : le choix sera envoyé au Pi à la reconnexion.", color = Soft, fontSize = 13.sp)
            HomeModes.values.forEach { value ->
                val selected = value == current
                val color = modeColor(value)
                Surface(
                    onClick = { if (!selected) controller.setMode(value); onDismiss() },
                    color = if (selected) color.copy(alpha = 0.18f) else SurfaceHigh,
                    border = if (selected) BorderStroke(2.dp, color) else null,
                    shape = RoundedCornerShape(16.dp),
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Row(Modifier.padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
                        Icon(modeIcon(value), contentDescription = null, tint = color, modifier = Modifier.size(32.dp))
                        Spacer(Modifier.width(14.dp))
                        Column(Modifier.weight(1f)) {
                            Text(
                                HomeModes.label(value) + if (selected) " · actif" else "",
                                fontWeight = FontWeight.Bold, fontSize = 18.sp
                            )
                            Text(modeHelp(value), color = Soft, fontSize = 13.sp)
                        }
                    }
                }
            }
            ScheduleExceptions(state, controller)
            Spacer(Modifier.size(12.dp))
        }
    }
}

@Composable
private fun ScheduleExceptions(state: MobileState, controller: MobileController) {
    val today = LocalDate.now()
    val existing = state.config
        .filter { it.kind == "schedule_exception" && !it.deleted }
        .filter { runCatching { !LocalDate.parse(it.data.optString("date")).isBefore(today) }.getOrDefault(false) }
        .sortedBy { it.data.optString("date") }
    var dayOffset by remember { mutableStateOf(1) }
    var profile by remember { mutableStateOf("weekend") }
    val profiles = listOf("weekday" to "Semaine", "weekend" to "Week-end", "away" to "Absent")
    val dayLabel = DateTimeFormatter.ofPattern("EEE d MMM", Locale.FRANCE)

    Text("Exception pour une journée", fontWeight = FontWeight.SemiBold, fontSize = 16.sp, modifier = Modifier.padding(top = 8.dp))
    Text("Ex. jour férié en semaine → profil Week-end.", color = Soft, fontSize = 13.sp)
    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        (0..13).forEach { offset ->
            val date = today.plusDays(offset.toLong())
            FilterChip(
                selected = dayOffset == offset,
                onClick = { dayOffset = offset },
                label = { Text(if (offset == 0) "Auj." else date.format(DateTimeFormatter.ofPattern("EEE d", Locale.FRANCE)), fontSize = 12.sp) }
            )
        }
    }
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        profiles.forEach { (value, label) ->
            FilterChip(selected = profile == value, onClick = { profile = value }, label = { Text(label) })
        }
    }
    OutlinedButton(
        onClick = { controller.addScheduleException(today.plusDays(dayOffset.toLong()).toString(), profile) },
        modifier = Modifier.fillMaxWidth()
    ) { Text("Ajouter · ${today.plusDays(dayOffset.toLong()).format(dayLabel)}") }
    existing.forEach { item ->
        val date = runCatching { LocalDate.parse(item.data.optString("date")).format(dayLabel) }.getOrDefault(item.data.optString("date"))
        val label = profiles.firstOrNull { it.first == item.data.optString("profile") }?.second ?: item.data.optString("profile")
        Surface(color = Ink, shape = RoundedCornerShape(12.dp), modifier = Modifier.fillMaxWidth()) {
            Row(Modifier.padding(start = 14.dp), verticalAlignment = Alignment.CenterVertically) {
                Text("$date → $label", modifier = Modifier.weight(1f))
                IconButton(onClick = { controller.deleteConfig(item) }) {
                    Icon(Icons.Rounded.Close, contentDescription = "Supprimer l’exception du $date", tint = Soft)
                }
            }
        }
    }
}
