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
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.foundation.LocalIndication
import androidx.compose.foundation.hoverable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsHoveredAsState
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.runtime.remember
import com.pcc.app.ui.theme.Palette
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.compositeOver
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.SolidColor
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
import com.pcc.app.ui.theme.HudType
import androidx.compose.ui.unit.sp

/**
 * The dashboard card. On the Home (4.5.0) a clean solid panel with a thin border and soft corners; a widget's own
 * colour only as a light tint in the corner when [aura] is given (Spotify). [classic] keeps the "aura glass" look of
 * 3.0.0 (Sonar, which stays as it was). Tiles inside a widget stay plain. Everything is drawn once and cached (no
 * blur, no per-frame work). Clickable when [onClick] is given, with a small press/hover response.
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
    /** Border color of a tile (e.g. the red "Spegni" button); null = the standard glass edge. */
    accent: Color? = null,
    /** The widget's own colour for the veil of light and the edge; defaults to [tint], then [glow]. */
    aura: Color? = null,
    classic: Boolean = false,
    content: @Composable ColumnScope.() -> Unit,
) {
    val fill = LocalFillRowHeight.current
    val inWidget = fill || LocalInWidget.current
    val shape = RoundedCornerShape(if (fill && !classic) CleanRadius else Tokens.radiusM)
    val colors = LocalPccColors.current
    val dark = colors.dark
    val base = MaterialTheme.colorScheme.surfaceContainer
    val interaction = remember { MutableInteractionSource() }
    val pressed by interaction.collectIsPressedAsState()
    val hovered by interaction.collectIsHoveredAsState()
    val scale by animateFloatAsState(if (pressed) 0.97f else 1f, tween(120), label = "press")
    val edge by animateFloatAsState(if (hovered || pressed) 1f else 0f, tween(160), label = "edge")
    // Sonar keeps the aura: veil of light, tinted edge and a soft glow in its colour.
    val widgetAura = if (classic && fill && dark && accent == null) (aura ?: tint ?: glow ?: Tokens.violetLight) else null
    val clean = fill && !classic && dark && accent == null
    val shadowColor = if (clean) null else glow ?: widgetAura?.copy(alpha = 0.6f)
    Column(
        modifier
            .then(if (fill) Modifier.fillMaxHeight() else Modifier)
            .then(if (onClick != null) Modifier.graphicsLayer { scaleX = scale; scaleY = scale } else Modifier)
            // Colored shadows render on Android 9+; older versions get a neutral shadow, which is harmless.
            .then(if (shadowColor != null && dark) Modifier.shadow(if (glow != null) 14.dp else 10.dp, shape, clip = false, ambientColor = shadowColor, spotColor = shadowColor) else Modifier)
            .clip(shape)
            .drawWithCache {
                val glass = when {
                    widgetAura != null -> Brush.verticalGradient(listOf(Color(0xEB141626), Color(0xF505060C)))
                    clean -> Brush.verticalGradient(listOf(CleanCard, CleanCard))
                    dark -> Brush.verticalGradient(listOf(base.copy(alpha = 0.80f), Palette.Background.copy(alpha = 0.86f)))
                    else -> Brush.verticalGradient(listOf(base, base))
                }
                val veilRadius = 170.dp.toPx()
                val wash = if (widgetAura != null) Brush.radialGradient(listOf(widgetAura.copy(alpha = 0.26f), widgetAura.copy(alpha = 0.08f), Color.Transparent),
                    center = Offset(size.width - 30.dp.toPx(), 0f), radius = veilRadius)
                    else if (clean) aura?.let { Brush.linearGradient(listOf(it.copy(alpha = 0.14f), Color.Transparent), Offset.Zero, Offset(size.width * 0.8f, size.height * 0.8f)) }
                    else tint?.let { Brush.linearGradient(listOf(it.copy(alpha = if (dark) 0.14f else 0.08f), Color.Transparent), Offset.Zero, Offset(size.width * 0.9f, size.height)) }
                val shine = Brush.horizontalGradient(listOf(Color.Transparent, Color.White.copy(alpha = if (dark) 0.10f else 0.5f), Color.Transparent))
                onDrawBehind {
                    drawRect(glass)
                    wash?.let { drawRect(it) }
                    if (!clean) drawRect(shine, size = Size(size.width, 1.dp.toPx()))
                }
            }
            .border(1.dp, when {
                widgetAura != null && !neonBorder -> SolidColor(widgetAura.copy(alpha = 0.32f + 0.3f * edge))
                clean && !neonBorder -> SolidColor(androidx.compose.ui.graphics.lerp(aura?.copy(alpha = 0.35f)?.compositeOver(CleanBorder) ?: CleanBorder, Tokens.violetLight, edge * 0.5f))
                else -> borderBrush(neonBorder, accent, colors.cardBorder, edge)
            }, shape)
            .then(if (onClick != null) Modifier.hoverable(interaction).clickable(interaction, LocalIndication.current, role = Role.Button, onClick = onClick) else Modifier)
            .padding(contentPadding),
    ) {
        // Cards are drawn with plain modifiers, not a Surface, so set the text/icon color explicitly
        // (otherwise it falls back to black on the dark theme).
        // Nested cards (tiles inside a card) must not stretch.
        CompositionLocalProvider(LocalContentColor provides MaterialTheme.colorScheme.onSurface, LocalFillRowHeight provides false,
            LocalInWidget provides inWidget, LocalClassicWidget provides (classic || LocalClassicWidget.current)) { content() }
    }
}

/** True inside a Home dashboard widget (its header and content take the widget style). */
val LocalInWidget = androidx.compose.runtime.staticCompositionLocalOf { false }
/** True inside a widget that keeps the 3.0.0 look (Sonar). */
val LocalClassicWidget = androidx.compose.runtime.staticCompositionLocalOf { false }

/** The clean Home style (4.5.0). */
val CleanCard = Color(0xFF10131F)
val CleanInner = Color(0xFF151929)
val CleanBorder = Color(0xFF232842)
val CleanRadius = 20.dp

private fun borderBrush(neon: Boolean, accent: Color?, plain: Color, highlight: Float): Brush = when {
    accent != null -> Brush.linearGradient(listOf(accent.copy(alpha = 0.85f), accent.copy(alpha = 0.35f + 0.4f * highlight), accent.copy(alpha = 0.7f)))
    neon -> Brush.linearGradient(listOf(Tokens.violet.copy(alpha = 0.95f), plain, Tokens.cyan.copy(alpha = 0.85f)))
    else -> Brush.linearGradient(listOf(Tokens.violet.copy(alpha = 0.45f + 0.4f * highlight), plain, Tokens.cyan.copy(alpha = 0.35f + 0.45f * highlight)))
}

/** HUD corner brackets just inside the card edge; drawn once per size. */
fun Modifier.hudBrackets(color: Color, inset: Dp = 6.dp, length: Dp = 12.dp, stroke: Dp = 1.5.dp): Modifier = drawWithCache {
    val i = inset.toPx(); val l = length.toPx(); val w = stroke.toPx()
    val r = size.width - i; val b = size.height - i
    val path = Path().apply {
        moveTo(i, i + l); lineTo(i, i); lineTo(i + l, i)
        moveTo(r - l, i); lineTo(r, i); lineTo(r, i + l)
        moveTo(r, b - l); lineTo(r, b); lineTo(r - l, b)
        moveTo(i + l, b); lineTo(i, b); lineTo(i, b - l)
    }
    val style = Stroke(w, cap = StrokeCap.Square)
    onDrawWithContent {
        drawContent()
        drawPath(path, color, style = style)
    }
}

/** Small colored icon in a rounded square, used as the leading mark of card headers and tiles. */
@Composable
fun IconBadge(icon: ImageVector, color: Color, modifier: Modifier = Modifier, size: Dp = 32.dp, contentDescription: String? = null) {
    val shape = RoundedCornerShape(size / 3.2f)
    Box(modifier.size(size).clip(shape).background(color.copy(alpha = 0.14f)).border(1.dp, color.copy(alpha = 0.35f), shape), contentAlignment = Alignment.Center) {
        Icon(icon, contentDescription, tint = color, modifier = Modifier.size(size * 0.56f))
    }
}

/** Card header: icon badge, title, and optional trailing content (actions). */
@Composable
fun CardHeader(title: String, icon: ImageVector? = null, color: Color = MaterialTheme.colorScheme.primary,
               leading: (@Composable () -> Unit)? = null, trailing: @Composable RowScope.() -> Unit = {}) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        if (leading != null) { leading(); Spacer(Modifier.width(10.dp)) }
        else if (icon != null && LocalInWidget.current && !LocalClassicWidget.current) { Icon(icon, null, tint = color, modifier = Modifier.size(18.dp)); Spacer(Modifier.width(9.dp)) }
        else if (icon != null) { IconBadge(icon, color, size = 28.dp); Spacer(Modifier.width(10.dp)) }
        // Sonar's title: HUD type, capitals with wide spacing. Elsewhere the plain title.
        if (LocalClassicWidget.current) Text(title.uppercase(), style = MaterialTheme.typography.titleSmall.copy(fontFamily = HudType.family, letterSpacing = 1.4.sp),
            color = MaterialTheme.colorScheme.onSurface.copy(alpha = 0.9f), modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
        else Text(title, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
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
/**
 * Backdrop of every screen: deep black, two soft violet/cyan glows and a faint digital grid. Drawn once per size
 * (cached), no animation.
 */
@Composable
fun AppBackdrop(modifier: Modifier = Modifier) {
    val colors = LocalPccColors.current
    val bg = MaterialTheme.colorScheme.background
    val gridColor = if (colors.dark) Tokens.cyan.copy(alpha = 0.035f) else Tokens.violet.copy(alpha = 0.04f)
    Box(modifier.fillMaxSize().drawWithCache {
        val glowA = Brush.radialGradient(listOf(colors.glowA, Color.Transparent), center = Offset(0f, 0f), radius = size.maxDimension * 0.75f)
        val glowB = Brush.radialGradient(listOf(colors.glowB, Color.Transparent), center = Offset(size.width, size.height * 0.25f), radius = size.maxDimension * 0.6f)
        val step = 32.dp.toPx()
        val lines = Path().apply {
            var x = 0f; while (x < size.width) { moveTo(x, 0f); lineTo(x, size.height); x += step }
            var y = 0f; while (y < size.height) { moveTo(0f, y); lineTo(size.width, y); y += step }
        }
        val hairline = Stroke(1f)
        onDrawBehind {
            drawRect(bg)
            drawPath(lines, gridColor, style = hairline)
            drawRect(glowA)
            drawRect(glowB)
        }
    })
}

/** True for cards inside an equal-height row of the dashboard: the card stretches to the row height. */
val LocalFillRowHeight = androidx.compose.runtime.staticCompositionLocalOf { false }
