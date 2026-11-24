package com.pcc.app.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.app.data.ThemeMode

/** Design tokens shared by every screen and module. */
object Tokens {
    val radiusS = 10.dp
    val radiusM = 16.dp
    val radiusL = 24.dp
    val gap = 12.dp
    val pad = 16.dp
    val ok = Color(0xFF34C77B)
    val warn = Color(0xFFFFB300)
    val danger = Color(0xFFEF5350)
    val muted = Color(0xFF8A919E)
}

data class UiScale(val factor: Float = 1f)
val LocalUiScale = staticCompositionLocalOf { UiScale() }

fun parseColor(hex: String, fallback: Color = Color(0xFF5B8DEF)): Color =
    runCatching { Color(android.graphics.Color.parseColor(hex)) }.getOrDefault(fallback)

private fun dark(accent: Color): ColorScheme = darkColorScheme(
    primary = accent, onPrimary = Color.White, secondary = accent.copy(alpha = 0.8f),
    background = Color(0xFF0E1014), onBackground = Color(0xFFE8EAED),
    surface = Color(0xFF161920), onSurface = Color(0xFFE8EAED),
    surfaceVariant = Color(0xFF1F232C), onSurfaceVariant = Color(0xFFB4BAC5),
    surfaceContainer = Color(0xFF1A1D24), surfaceContainerHigh = Color(0xFF22262F),
    outline = Color(0xFF2E333D), error = Tokens.danger,
)

private fun light(accent: Color): ColorScheme = lightColorScheme(
    primary = accent, onPrimary = Color.White,
    background = Color(0xFFF6F7F9), surface = Color.White, surfaceVariant = Color(0xFFEEF0F3),
    surfaceContainer = Color(0xFFF1F3F6), surfaceContainerHigh = Color(0xFFE9ECF0), outline = Color(0xFFD5D9E0), error = Tokens.danger,
)

private val typography = Typography(
    headlineMedium = TextStyle(fontSize = 26.sp, fontWeight = FontWeight.SemiBold, letterSpacing = (-0.5).sp),
    titleLarge = TextStyle(fontSize = 20.sp, fontWeight = FontWeight.SemiBold),
    titleMedium = TextStyle(fontSize = 16.sp, fontWeight = FontWeight.Medium),
    bodyMedium = TextStyle(fontSize = 14.sp),
    labelSmall = TextStyle(fontSize = 11.sp, fontWeight = FontWeight.Medium, letterSpacing = 0.4.sp),
)

@Composable
fun PccTheme(mode: ThemeMode, accentHex: String, content: @Composable () -> Unit) {
    val darkTheme = when (mode) { ThemeMode.DARK -> true; ThemeMode.LIGHT -> false; ThemeMode.SYSTEM -> isSystemInDarkTheme() }
    val accent = parseColor(accentHex)
    MaterialTheme(
        colorScheme = if (darkTheme) dark(accent) else light(accent),
        typography = typography,
        shapes = Shapes(small = RoundedCornerShape(Tokens.radiusS), medium = RoundedCornerShape(Tokens.radiusM), large = RoundedCornerShape(Tokens.radiusL)),
        content = content,
    )
}
