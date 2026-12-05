package fr.homedomotic.mobile.ui.device

import fr.homedomotic.mobile.device.observedSummary
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import fr.homedomotic.mobile.device.DeviceProfile
import fr.homedomotic.mobile.device.IconKind
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Mint
import fr.homedomotic.mobile.ui.theme.Soft
import fr.homedomotic.mobile.ui.theme.SurfaceHigh
import kotlin.math.roundToInt

@Composable
fun DeviceCard(
    profile: DeviceProfile,
    onIconClick: () -> Unit,
    onOpen: () -> Unit
) {
    val offline = profile.device.availability == "offline"
    Surface(
        color = cardBackground(profile, offline),
        shape = RoundedCornerShape(16.dp),
        modifier = Modifier.fillMaxWidth()
    ) {
        Row(
            Modifier
                .then(
                    if (profile is DeviceProfile.Light && !offline && profile.powerOn != false) {
                        Modifier.background(lightCardBrush(profile), RoundedCornerShape(16.dp))
                    } else Modifier
                )
                .padding(12.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Box(
                Modifier
                    .size(48.dp)
                    .clip(CircleShape)
                    .background(profile.accentColor ?: Mint)
                    .clickable(onClick = onIconClick)
                    .semantics { contentDescription = iconActionLabel(profile) },
                contentAlignment = Alignment.Center
            ) {
                Text(iconGlyph(profile.iconKind), fontSize = 20.sp, color = Color(0xFF10151E))
            }
            Spacer(Modifier.width(12.dp))
            Column(
                Modifier
                    .weight(1f)
                    .clickable(onClick = onOpen)
            ) {
                Text(profile.device.name, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(
                    if (offline) "Hors ligne · ${profile.observedSummary()}" else profile.observedSummary(),
                    color = if (offline) Danger else Soft,
                    fontSize = 13.sp,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis
                )
            }
            Text("›", color = Gold, fontSize = 24.sp, modifier = Modifier.clickable(onClick = onOpen))
        }
    }
}

private fun cardBackground(profile: DeviceProfile, offline: Boolean): Color {
    if (profile !is DeviceProfile.Light) return SurfaceHigh
    if (offline || profile.powerOn == false) return Color(0xFF1A1418)
    return SurfaceHigh
}

/** Teinte le fond comme le web (`lightCardBackground`) : couleur + intensité. */
private fun lightCardBrush(profile: DeviceProfile.Light): Brush {
    val accent = profile.accentColor ?: Color(0xFFF2C27A)
    val pct = ((profile.brightnessPct ?: 70).coerceIn(0, 100) / 100f).coerceIn(0.18f, 1f)
    val alpha = ((40 + pct * 140).roundToInt().coerceIn(0, 255)) / 255f
    val tinted = accent.copy(alpha = alpha)
    val endStop = 0.55f + pct * 0.25f
    return Brush.linearGradient(
        0f to tinted,
        endStop to Color(0xFF241922),
        1f to Color(0xFF241922)
    )
}

private fun iconActionLabel(profile: DeviceProfile): String = when (profile) {
    is DeviceProfile.Light -> if (profile.canPower) {
        if (profile.powerOn == true) "Éteindre ${profile.device.name}" else "Allumer ${profile.device.name}"
    } else "Contrôler ${profile.device.name}"
    is DeviceProfile.Switch ->
        if (profile.powerOn == true) "Éteindre ${profile.device.name}" else "Allumer ${profile.device.name}"
    is DeviceProfile.Cover -> if (profile.canState) {
        val moving = fr.homedomotic.mobile.device.CoverMotion.current(profile.device.id)
        when {
            moving != null -> "Stop ${profile.device.name}"
            profile.state == "CLOSE" || (profile.position != null && profile.position <= 10) ->
                "Ouvrir ${profile.device.name}"
            else -> "Fermer ${profile.device.name}"
        }
    } else "Contrôler ${profile.device.name}"
    else -> "Contrôler ${profile.device.name}"
}

private fun iconGlyph(kind: IconKind): String = when (kind) {
    IconKind.Light -> "☀"
    IconKind.Sensor -> "◎"
    IconKind.Cover -> "≡"
    IconKind.Switch -> "⏻"
    IconKind.Remote -> "▤"
    IconKind.Generic -> "•"
}
