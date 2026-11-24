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

/**
 * BLACK × PURPLE × CYAN. The only place raw colors are defined: black is the structure, violet the identity
 * (primary actions, selection, main sliders and charts), cyan the secondary accent (live data, connection,
 * secondary controls). Text is white / light grey, never violet or cyan when that would hurt readability.
 */
object Palette {
    // Dark (default)
    val Background = Color(0xFF090A0F)
    val BackgroundAlt = Color(0xFF10121A)
    val Card = Color(0xFF171923)
    val CardAlt = Color(0xFF1D2030)
    val Border = Color(0xFF303447)
    val Text = Color(0xFFF8FAFC)
    val TextSecondary = Color(0xFFB8C0D0)
    val TextDisabled = Color(0xFF788196)

    /** #8B5CF6 from the brief, nudged so white button text reaches 4.5:1 while staying visible on cards. */
    val Violet = Color(0xFF8555F2)
    val VioletLight = Color(0xFFA78BFA)
    val Cyan = Color(0xFF22D3EE)
    val CyanLight = Color(0xFF67E8F9)

    val Success = Color(0xFF4ADE80)
    val Error = Color(0xFFFB7185)
    val Warning = Color(0xFFFBBF24)

    // Light (optional): same identity, darker accents so they keep contrast on white.
    val LightBackground = Color(0xFFF6F5FB)
    val LightCard = Color(0xFFFFFFFF)
    val LightCardAlt = Color(0xFFEFECF9)
    val LightBorder = Color(0xFFDCD8EC)
    val LightText = Color(0xFF0F1020)
    val LightTextSecondary = Color(0xFF4A5068)
    val LightViolet = Color(0xFF6D28D9)
    val LightCyan = Color(0xFF0E7490)
    val LightError = Color(0xFFBE123C)
}

/** Spacing (multiples of 4 dp), radii and the accent roles used by every screen and widget. */
object Tokens {
    val radiusS = 12.dp
    val radiusM = 20.dp
    val radiusL = 28.dp
    val space4 = 4.dp
    val space8 = 8.dp
    val gap = 12.dp
    val pad = 16.dp
    val space24 = 24.dp
    val space32 = 32.dp

    val violet = Palette.Violet
    val violetLight = Palette.VioletLight
    val cyan = Palette.Cyan
    val cyanLight = Palette.CyanLight

    val ok = Palette.Success
    val warn = Palette.Warning
    val danger = Palette.Error
    /** Neutral grey for inactive marks (no data, muted channel). Readable on both themes. */
    val muted = Color(0xFF858DA2)
}

/** Colors Material's scheme has no slot for: card borders, the backdrop glow, metric colors. */
@Immutable
data class PccColors(
    val dark: Boolean,
    val cardBorder: Color,
    val glowA: Color,
    val glowB: Color,
    val cpu: Color = Palette.Cyan,
    val ram: Color = Palette.Violet,
    val gpu: Color = Palette.VioletLight,
    val disk: Color = Palette.CyanLight,
    val net: Color = Palette.Cyan,
)

val LocalPccColors = staticCompositionLocalOf { PccColors(true, Palette.Border, Palette.Violet, Palette.Cyan) }

data class UiScale(val factor: Float = 1f)
val LocalUiScale = staticCompositionLocalOf { UiScale() }

fun parseColor(hex: String, fallback: Color = Palette.Violet): Color =
    runCatching { Color(android.graphics.Color.parseColor(hex)) }.getOrDefault(fallback)

internal fun pccDarkScheme(accent: Color = Palette.Violet): ColorScheme = darkColorScheme(
    primary = accent, onPrimary = readableOn(accent),
    primaryContainer = accent.copy(alpha = 0.24f).compositeOver(Palette.Card), onPrimaryContainer = Palette.Text,
    secondary = Palette.Cyan, onSecondary = Palette.Background,
    secondaryContainer = Palette.Cyan.copy(alpha = 0.18f).compositeOver(Palette.Card), onSecondaryContainer = Palette.Text,
    tertiary = Palette.VioletLight, onTertiary = Palette.Background,
    background = Palette.Background, onBackground = Palette.Text,
    surface = Palette.BackgroundAlt, onSurface = Palette.Text,
    surfaceVariant = Palette.CardAlt, onSurfaceVariant = Palette.TextSecondary,
    surfaceContainerLowest = Palette.Background, surfaceContainerLow = Palette.BackgroundAlt,
    surfaceContainer = Palette.Card, surfaceContainerHigh = Palette.CardAlt, surfaceContainerHighest = Color(0xFF252839),
    inverseSurface = Palette.Text, inverseOnSurface = Palette.Background, inversePrimary = Palette.LightViolet,
    outline = Palette.Border, outlineVariant = Color(0xFF252839),
    error = Palette.Error, onError = Palette.Background, errorContainer = Palette.Error.copy(alpha = 0.2f).compositeOver(Palette.Card), onErrorContainer = Palette.Text,
    scrim = Color.Black,
)

internal fun pccLightScheme(accent: Color = Palette.LightViolet): ColorScheme = lightColorScheme(
    primary = accent, onPrimary = readableOn(accent),
    primaryContainer = accent.copy(alpha = 0.14f).compositeOver(Color.White), onPrimaryContainer = Palette.LightText,
    secondary = Palette.LightCyan, onSecondary = Color.White,
    secondaryContainer = Palette.LightCyan.copy(alpha = 0.12f).compositeOver(Color.White), onSecondaryContainer = Palette.LightText,
    tertiary = Palette.LightViolet, onTertiary = Color.White,
    background = Palette.LightBackground, onBackground = Palette.LightText,
    surface = Palette.LightCard, onSurface = Palette.LightText,
    surfaceVariant = Palette.LightCardAlt, onSurfaceVariant = Palette.LightTextSecondary,
    surfaceContainerLowest = Color.White, surfaceContainerLow = Palette.LightBackground,
    surfaceContainer = Palette.LightCard, surfaceContainerHigh = Palette.LightCardAlt, surfaceContainerHighest = Color(0xFFE5E1F4),
    inverseSurface = Palette.LightText, inverseOnSurface = Color.White, inversePrimary = Palette.VioletLight,
    outline = Palette.LightBorder, outlineVariant = Color(0xFFE8E5F3),
    error = Palette.LightError, onError = Color.White,
    scrim = Color.Black,
)

/** Type scale: page titles, section titles, card titles, big numeric values, body, captions. */
internal val PccTypography = Typography(
    displaySmall = TextStyle(fontSize = 34.sp, lineHeight = 40.sp, fontWeight = FontWeight.Bold, letterSpacing = (-0.8).sp),
    headlineMedium = TextStyle(fontSize = 28.sp, lineHeight = 34.sp, fontWeight = FontWeight.Bold, letterSpacing = (-0.5).sp),
    headlineSmall = TextStyle(fontSize = 22.sp, lineHeight = 28.sp, fontWeight = FontWeight.SemiBold, letterSpacing = (-0.3).sp),
    titleLarge = TextStyle(fontSize = 20.sp, lineHeight = 26.sp, fontWeight = FontWeight.SemiBold, letterSpacing = (-0.2).sp),
    titleMedium = TextStyle(fontSize = 16.sp, lineHeight = 22.sp, fontWeight = FontWeight.SemiBold),
    titleSmall = TextStyle(fontSize = 14.sp, lineHeight = 20.sp, fontWeight = FontWeight.SemiBold),
    bodyLarge = TextStyle(fontSize = 16.sp, lineHeight = 22.sp),
    bodyMedium = TextStyle(fontSize = 14.sp, lineHeight = 20.sp),
    bodySmall = TextStyle(fontSize = 12.sp, lineHeight = 16.sp),
    labelLarge = TextStyle(fontSize = 14.sp, lineHeight = 20.sp, fontWeight = FontWeight.Medium),
    labelMedium = TextStyle(fontSize = 12.sp, lineHeight = 16.sp, fontWeight = FontWeight.Medium),
    labelSmall = TextStyle(fontSize = 11.sp, lineHeight = 16.sp, fontWeight = FontWeight.Medium, letterSpacing = 0.4.sp),
)

@Composable
fun PccTheme(mode: ThemeMode, accentHex: String, content: @Composable () -> Unit) {
    val darkTheme = when (mode) { ThemeMode.DARK -> true; ThemeMode.LIGHT -> false; ThemeMode.SYSTEM -> isSystemInDarkTheme() }
    val accent = parseColor(accentHex)
    val extra = if (darkTheme) PccColors(true, cardBorder = Palette.Border, glowA = accent.copy(alpha = 0.14f), glowB = Palette.Cyan.copy(alpha = 0.07f))
        else PccColors(false, cardBorder = Palette.LightBorder, glowA = accent.copy(alpha = 0.08f), glowB = Palette.LightCyan.copy(alpha = 0.06f),
            cpu = Palette.LightCyan, ram = Palette.LightViolet, gpu = Color(0xFF7C3AED), disk = Color(0xFF0891B2), net = Palette.LightCyan)
    CompositionLocalProvider(LocalPccColors provides extra) {
        MaterialTheme(
            // The light theme keeps the user's accent only if it is dark enough to read on white.
            colorScheme = if (darkTheme) pccDarkScheme(accent) else pccLightScheme(if (accent.luminanceSafe() < 0.35f) accent else Palette.LightViolet),
            typography = PccTypography,
            shapes = Shapes(small = RoundedCornerShape(Tokens.radiusS), medium = RoundedCornerShape(Tokens.radiusM), large = RoundedCornerShape(Tokens.radiusL)),
            content = content,
        )
    }
}

/** Relative luminance (WCAG) in 0..1. */
fun Color.luminanceSafe(): Float {
    fun ch(c: Float) = if (c <= 0.03928f) c / 12.92f else Math.pow(((c + 0.055f) / 1.055f).toDouble(), 2.4).toFloat()
    return 0.2126f * ch(red) + 0.7152f * ch(green) + 0.0722f * ch(blue)
}

/** WCAG contrast ratio between two opaque colors (1..21). */
fun contrast(a: Color, b: Color): Float {
    val la = a.luminanceSafe(); val lb = b.luminanceSafe()
    return (maxOf(la, lb) + 0.05f) / (minOf(la, lb) + 0.05f)
}

/** White text on [bg] when it reaches 4.5:1, otherwise the near-black background color (custom accents). */
fun readableOn(bg: Color): Color = if (contrast(Color.White, bg) >= 4.5f) Color.White else Palette.Background
