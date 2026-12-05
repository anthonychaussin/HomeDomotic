package fr.homedomotic.mobile.ui.theme

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

val Ink = Color(0xFF10151E)
val Surface = Color(0xFF1D2632)
val SurfaceHigh = Color(0xFF293544)
val Gold = Color(0xFFF2C27A)
val Mint = Color(0xFF7ADBCB)
val Soft = Color(0xFFB8C6D2)
val Danger = Color(0xFFFFA5A5)
val OnSurface = Color(0xFFF4F6F8)

@Composable
fun HomeTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = darkColorScheme(
            primary = Gold,
            secondary = Mint,
            background = Ink,
            surface = Surface,
            onSurface = OnSurface,
            onBackground = OnSurface,
            error = Danger
        ),
        content = content
    )
}
