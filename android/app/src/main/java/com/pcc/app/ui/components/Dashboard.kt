package com.pcc.app.ui.components

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.material3.LocalContentColor
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.LocalPccColors
import com.pcc.app.ui.theme.Tokens

/**
 * The dashboard card: rounded, hairline border, optional color wash from the top-left ([tint]).
 * Clickable when [onClick] is given.
 */
@Composable
fun GlassCard(
    modifier: Modifier = Modifier,
    tint: Color? = null,
    onClick: (() -> Unit)? = null,
    contentPadding: PaddingValues = PaddingValues(Tokens.pad),
    /** Neon accent: colored outer glow (and a violet→cyan border when [neonBorder]). Only on a few key cards. */
    glow: Color? = null,
    neonBorder: Boolean = false,
    content: @Composable ColumnScope.() -> Unit,
) {
    val shape = RoundedCornerShape(Tokens.radiusM)
    val base = MaterialTheme.colorScheme.surfaceContainer
    val dark = LocalPccColors.current.dark
    val wash = if (tint != null) Brush.linearGradient(listOf(tint.copy(alpha = if (dark) 0.16f else 0.10f), base), start = Offset.Zero, end = Offset(900f, 900f))
        else null
    val fill = LocalFillRowHeight.current
    val borderBrush = if (neonBorder) Brush.linearGradient(listOf(Tokens.violet.copy(alpha = 0.9f), LocalPccColors.current.cardBorder, Tokens.cyan.copy(alpha = 0.8f)))
        else androidx.compose.ui.graphics.SolidColor(LocalPccColors.current.cardBorder)
    Column(
        modifier
            .then(if (fill) Modifier.fillMaxHeight() else Modifier)
            // Colored shadows render on Android 9+; older versions get a neutral shadow, which is harmless.
            .then(if (glow != null && dark) Modifier.shadow(16.dp, shape, clip = false, ambientColor = glow, spotColor = glow) else Modifier)
            .clip(shape)
            .background(base)
            .then(if (wash != null) Modifier.background(wash) else Modifier)
            .border(1.dp, borderBrush, shape)
            .then(if (onClick != null) Modifier.clickable(role = Role.Button, onClick = onClick) else Modifier)
            .padding(contentPadding),
    ) {
        // Cards are drawn with plain modifiers, not a Surface, so set the text/icon color explicitly
        // (otherwise it falls back to black on the dark theme).
        // Nested cards (tiles inside a card) must not stretch.
        CompositionLocalProvider(LocalContentColor provides MaterialTheme.colorScheme.onSurface, LocalFillRowHeight provides false) { content() }
    }
}

/** Small colored icon in a rounded square, used as the leading mark of card headers and tiles. */
@Composable
fun IconBadge(icon: ImageVector, color: Color, modifier: Modifier = Modifier, size: Dp = 32.dp, contentDescription: String? = null) {
    Box(modifier.size(size).clip(RoundedCornerShape(size / 3.2f)).background(color.copy(alpha = 0.16f)), contentAlignment = Alignment.Center) {
        Icon(icon, contentDescription, tint = color, modifier = Modifier.size(size * 0.56f))
    }
}

/** Card header: icon badge, title, and optional trailing content (actions). */
@Composable
fun CardHeader(title: String, icon: ImageVector? = null, color: Color = MaterialTheme.colorScheme.primary,
               leading: (@Composable () -> Unit)? = null, trailing: @Composable RowScope.() -> Unit = {}) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        if (leading != null) { leading(); Spacer(Modifier.width(10.dp)) }
        else if (icon != null) { IconBadge(icon, color, size = 28.dp); Spacer(Modifier.width(10.dp)) }
        Text(title, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
        trailing()
    }
}

/** Rounded status pill ("Connected", "Offline"…) with a colored dot. */
@Composable
fun StatusPill(text: String, color: Color, modifier: Modifier = Modifier) {
    Row(
        modifier.clip(CircleShape).background(color.copy(alpha = 0.14f)).padding(horizontal = 10.dp, vertical = 4.dp),
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        StatusDot(color)
        Text(text, style = MaterialTheme.typography.labelMedium, color = color, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

/**
 * Circular gauge. [fraction] null = no data (track only). Animates between samples with a short tween,
 * which is cheap: only the draw phase reruns.
 */
@Composable
fun RingGauge(fraction: Float?, color: Color, modifier: Modifier = Modifier, size: Dp = 56.dp, stroke: Dp = 7.dp, content: @Composable () -> Unit = {}) {
    val target = (fraction ?: 0f).coerceIn(0f, 1f)
    val animated by animateFloatAsState(target, tween(600), label = "ring")
    val track = MaterialTheme.colorScheme.surfaceVariant
    Box(modifier.size(size), contentAlignment = Alignment.Center) {
        Canvas(Modifier.size(size)) {
            val w = stroke.toPx()
            val arc = Size(this.size.width - w, this.size.height - w)
            val topLeft = Offset(w / 2, w / 2)
            drawArc(track, 0f, 360f, false, topLeft, arc, style = Stroke(w))
            if (fraction != null && animated > 0f) {
                // Neon: two wider, fainter passes under the arc.
                drawArc(color, -90f, 360f * animated, false, topLeft, arc, alpha = 0.12f, style = Stroke(w * 2.4f, cap = StrokeCap.Round))
                drawArc(color, -90f, 360f * animated, false, topLeft, arc, alpha = 0.22f, style = Stroke(w * 1.6f, cap = StrokeCap.Round))
                drawArc(Brush.sweepGradient(listOf(color.copy(alpha = 0.55f), color, color)), -90f, 360f * animated, false, topLeft, arc, style = Stroke(w, cap = StrokeCap.Round))
            }
        }
        content()
    }
}

/**
 * Line chart of recent samples with a soft fill. [max] fixes the scale (100 for percentages); otherwise it
 * adapts to the data. Nothing is drawn with fewer than two samples.
 */
@Composable
fun Sparkline(values: List<Float>, color: Color, modifier: Modifier = Modifier, max: Float? = 100f) {
    Canvas(modifier.fillMaxWidth().height(36.dp)) {
        if (values.size < 2) return@Canvas
        val top = (max ?: values.max()).coerceAtLeast(1f)
        val stepX = size.width / (values.size - 1)
        fun y(v: Float) = size.height - (v / top).coerceIn(0f, 1f) * (size.height - 3.dp.toPx()) - 1.5.dp.toPx()
        val line = Path().apply {
            moveTo(0f, y(values[0]))
            for (i in 1 until values.size) {
                val x0 = (i - 1) * stepX; val x1 = i * stepX
                val cx = (x0 + x1) / 2
                cubicTo(cx, y(values[i - 1]), cx, y(values[i]), x1, y(values[i]))
            }
        }
        val fill = Path().apply { addPath(line); lineTo(size.width, size.height); lineTo(0f, size.height); close() }
        drawPath(fill, Brush.verticalGradient(listOf(color.copy(alpha = 0.28f), Color.Transparent)))
        drawPath(line, color, alpha = 0.22f, style = Stroke(6.dp.toPx(), cap = StrokeCap.Round, join = StrokeJoin.Round)) // neon halo
        drawPath(line, color, style = Stroke(2.dp.toPx(), cap = StrokeCap.Round, join = StrokeJoin.Round))
    }
}

/** Placeholder block shown while data is loading. */
@Composable
fun SkeletonLine(modifier: Modifier = Modifier, height: Dp = 12.dp) {
    Box(modifier.height(height).clip(RoundedCornerShape(height / 2)).background(MaterialTheme.colorScheme.surfaceVariant))
}
/** Soft glow behind every screen (two radial gradients) — drawn once, no animation. */
@Composable
fun AppBackdrop(modifier: Modifier = Modifier) {
    val colors = LocalPccColors.current
    Box(modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
        Box(Modifier.fillMaxSize().background(Brush.radialGradient(listOf(colors.glowA, Color.Transparent), center = androidx.compose.ui.geometry.Offset(0f, 0f), radius = 1400f)))
        Box(Modifier.fillMaxSize().background(Brush.radialGradient(listOf(colors.glowB, Color.Transparent), center = androidx.compose.ui.geometry.Offset(Float.POSITIVE_INFINITY, 300f), radius = 1100f)))
    }
}

/** True for cards inside an equal-height row of the dashboard: the card stretches to the row height. */
val LocalFillRowHeight = androidx.compose.runtime.staticCompositionLocalOf { false }
