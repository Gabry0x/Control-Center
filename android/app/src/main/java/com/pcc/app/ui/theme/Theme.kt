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
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.compositeOver
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.app.data.ThemeMode

/** Design tokens shared by every screen and module. */
object Tokens {
    val radiusS = 12.dp
    val radiusM = 20.dp
    val radiusL = 28.dp
    val gap = 12.dp
    val pad = 16.dp

    // Accent family: violet → blue → cyan, plus semantic colors.
    val violet = Color(0xFF7C5CFF)
    val blue = Color(0xFF3B82F6)
    val cyan = Color(0xFF22D3EE)
    val green = Color(0xFF22C55E)
    val orange = Color(0xFFF59E0B)
    val pink = Color(0xFFEC4899)
    val spotify = Color(0xFF1DB954)

    val ok = Color(0xFF22C55E)
    val warn = Color(0xFFF59E0B)
    val danger = Color(0xFFEF4444)
    val muted = Color(0xFF8A91A8)
}

/** Colors that Material's scheme has no slot for: card borders, the app backdrop glow, metric colors. */
@Immutable
data class PccColors(
    val dark: Boolean,
    val cardBorder: Color,
    val glowA: Color,
    val glowB: Color,
    val cpu: Color = Tokens.blue,
    val ram: Color = Tokens.violet,
    val gpu: Color = Tokens.green,
    val disk: Color = Tokens.orange,
    val net: Color = Tokens.cyan,
)

val LocalPccColors = staticCompositionLocalOf { PccColors(true, Color(0x22FFFFFF), Tokens.violet, Tokens.blue) }

data class UiScale(val factor: Float = 1f)
val LocalUiScale = staticCompositionLocalOf { UiScale() }

fun parseColor(hex: String, fallback: Color = Tokens.violet): Color =
    runCatching { Color(android.graphics.Color.parseColor(hex)) }.getOrDefault(fallback)

private fun dark(accent: Color): ColorScheme = darkColorScheme(
    primary = accent, onPrimary = Color.White, secondary = Tokens.cyan, onSecondary = Color(0xFF04121A), tertiary = Tokens.blue,
    primaryContainer = accent.copy(alpha = 0.22f).compositeOver(Color(0xFF12152A)), onPrimaryContainer = Color.White,
    background = Color(0xFF080A14), onBackground = Color(0xFFECEEF6),
    surface = Color(0xFF0E1120), onSurface = Color(0xFFECEEF6),
    surfaceVariant = Color(0xFF1C2136), onSurfaceVariant = Color(0xFF9AA2BD),
    surfaceContainerLowest = Color(0xFF080A14), surfaceContainerLow = Color(0xFF0F1222),
    surfaceContainer = Color(0xFF13172A), surfaceContainerHigh = Color(0xFF1A1F35), surfaceContainerHighest = Color(0xFF212741),
    outline = Color(0xFF2A3050), outlineVariant = Color(0xFF1F2440), error = Tokens.danger,
)

private fun light(accent: Color): ColorScheme = lightColorScheme(
    primary = accent, onPrimary = Color.White, secondary = Color(0xFF0891B2), tertiary = Tokens.blue,
    primaryContainer = accent.copy(alpha = 0.14f).compositeOver(Color.White), onPrimaryContainer = Color(0xFF1A1040),
    background = Color(0xFFF3F4FA), onBackground = Color(0xFF12142A),
    surface = Color.White, onSurface = Color(0xFF12142A),
    surfaceVariant = Color(0xFFE9EBF5), onSurfaceVariant = Color(0xFF5A6080),
    surfaceContainerLowest = Color.White, surfaceContainerLow = Color(0xFFF8F9FD),
    surfaceContainer = Color.White, surfaceContainerHigh = Color(0xFFF1F2F9), surfaceContainerHighest = Color(0xFFE8EAF4),
    outline = Color(0xFFDADDEB), outlineVariant = Color(0xFFE6E8F2), error = Tokens.danger,
)

private val typography = Typography(
    displaySmall = TextStyle(fontSize = 34.sp, fontWeight = FontWeight.Bold, letterSpacing = (-0.8).sp),
    headlineMedium = TextStyle(fontSize = 26.sp, fontWeight = FontWeight.Bold, letterSpacing = (-0.5).sp),
    headlineSmall = TextStyle(fontSize = 22.sp, fontWeight = FontWeight.SemiBold, letterSpacing = (-0.3).sp),
    titleLarge = TextStyle(fontSize = 20.sp, fontWeight = FontWeight.SemiBold, letterSpacing = (-0.2).sp),
    titleMedium = TextStyle(fontSize = 16.sp, fontWeight = FontWeight.SemiBold),
    titleSmall = TextStyle(fontSize = 14.sp, fontWeight = FontWeight.SemiBold),
    bodyLarge = TextStyle(fontSize = 16.sp),
    bodyMedium = TextStyle(fontSize = 14.sp),
    bodySmall = TextStyle(fontSize = 12.sp),
    labelLarge = TextStyle(fontSize = 14.sp, fontWeight = FontWeight.Medium),
    labelMedium = TextStyle(fontSize = 12.sp, fontWeight = FontWeight.Medium),
    labelSmall = TextStyle(fontSize = 11.sp, fontWeight = FontWeight.Medium, letterSpacing = 0.4.sp),
)

@Composable
fun PccTheme(mode: ThemeMode, accentHex: String, content: @Composable () -> Unit) {
    val darkTheme = when (mode) { ThemeMode.DARK -> true; ThemeMode.LIGHT -> false; ThemeMode.SYSTEM -> isSystemInDarkTheme() }
    val accent = parseColor(accentHex)
    val extra = if (darkTheme) PccColors(true, cardBorder = Color(0x1FFFFFFF), glowA = accent.copy(alpha = 0.16f), glowB = Tokens.blue.copy(alpha = 0.10f))
        else PccColors(false, cardBorder = Color(0x14000040), glowA = accent.copy(alpha = 0.10f), glowB = Tokens.cyan.copy(alpha = 0.08f))
    CompositionLocalProvider(LocalPccColors provides extra) {
        MaterialTheme(
            colorScheme = if (darkTheme) dark(accent) else light(accent),
            typography = typography,
            shapes = Shapes(small = RoundedCornerShape(Tokens.radiusS), medium = RoundedCornerShape(Tokens.radiusM), large = RoundedCornerShape(Tokens.radiusL)),
            content = content,
        )
    }
}
