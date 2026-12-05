package fr.homedomotic.mobile.ui.controls

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import fr.homedomotic.mobile.ui.theme.Gold
import fr.homedomotic.mobile.ui.theme.Soft

private val palette = listOf(
    "#FF0000", "#FF6A00", "#FFD100", "#7CFF00", "#00E676",
    "#00E5FF", "#2979FF", "#7C4DFF", "#E040FB", "#FF4081",
    "#FFFFFF", "#FFAA66", "#FFCC99", "#88CCFF", "#224466"
)

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun ColorControls(selectedHex: String?, enabled: Boolean, onSelect: (String) -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Text("Couleur", color = Soft)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(10.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            palette.forEach { hex ->
                val color = runCatching { Color(("FF" + hex.removePrefix("#")).toLong(16)) }.getOrDefault(Color.Gray)
                val selected = selectedHex?.equals(hex, ignoreCase = true) == true
                Box(
                    Modifier
                        .size(36.dp)
                        .clip(CircleShape)
                        .background(color)
                        .then(if (selected) Modifier.border(2.dp, Gold, CircleShape) else Modifier)
                        .clickable(enabled = enabled) { onSelect(hex) }
                )
            }
        }
    }
}
