package fr.homedomotic.mobile.ui.device

import fr.homedomotic.mobile.device.observedSummary
import androidx.compose.foundation.BorderStroke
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
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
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
import fr.homedomotic.mobile.ui.theme.Danger
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.OnSurface
import fr.homedomotic.mobile.ui.theme.Soft
import fr.homedomotic.mobile.ui.theme.SurfaceHigh
import kotlin.math.roundToInt

@Composable
fun DeviceCard(
    profile: DeviceProfile,
    onIconClick: () -> Unit,
    onOpen: () -> Unit,
    pending: Boolean = false
) {
    val offline = profile.device.availability == "offline"
    val active = !offline && profile.isActive()
    Surface(
        onClick = onOpen,
        color = cardBackground(profile, offline),
        shape = RoundedCornerShape(16.dp),
        border = if (active) BorderStroke(1.dp, (profile.accentColor ?: Gold).copy(alpha = 0.7f)) else null,
        modifier = Modifier.fillMaxWidth()
    ) {
        Row(
            Modifier
                .then(
                    if (profile is DeviceProfile.Light && !offline && profile.powerOn == true) {
                        Modifier.background(lightCardBrush(profile), RoundedCornerShape(16.dp))
                    } else Modifier
                )
                .padding(horizontal = 10.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Box(
                Modifier
                    .size(44.dp)
                    .clip(CircleShape)
                    .background(
                        when {
                            offline -> Color(0xFF3A2A2E)
                            active -> profile.accentColor ?: Gold
                            else -> Color(0xFF34404F)
                        }
                    )
                    .clickable(onClick = onIconClick)
                    .semantics { contentDescription = iconActionLabel(profile) },
                contentAlignment = Alignment.Center
            ) {
                Icon(
                    deviceIcon(profile),
                    contentDescription = null,
                    tint = if (active) Color(0xFF10151E) else Soft,
                    modifier = Modifier.size(24.dp)
                )
                if (pending) CircularProgressIndicator(
                    modifier = Modifier.size(44.dp),
                    strokeWidth = 2.5.dp,
                    color = Gold
                )
            }
            Spacer(Modifier.width(10.dp))
            Column(Modifier.weight(1f)) {
                Text(
                    profile.device.name,
                    fontWeight = FontWeight.SemiBold,
                    fontSize = 15.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )
                Text(
                    when {
                        pending -> "Envoi…"
                        offline -> "Hors ligne"
                        else -> profile.observedSummary()
                    },
                    color = when {
                        pending -> Gold
                        offline -> Danger
                        active -> OnSurface
                        else -> Soft
                    },
                    fontSize = 13.sp,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis
                )
            }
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
