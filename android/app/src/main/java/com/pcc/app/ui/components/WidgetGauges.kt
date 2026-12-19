package com.pcc.app.ui.components

import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.size
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.LocalHudEffects
import com.pcc.app.ui.theme.Tokens

/**
 * Open arc gauge (270°, gap at the bottom) used by the hardware widgets: a faint track, the value arc with a soft
 * halo and a dotted inner ring. [fraction] null = no data (track only).
 */
@Composable
fun ArcGauge(fraction: Float?, color: Color, modifier: Modifier = Modifier, size: Dp = 64.dp, stroke: Dp = 6.dp) {
    val animated by animateFloatAsState((fraction ?: 0f).coerceIn(0f, 1f), tween(700), label = "arc")
    val track = MaterialTheme.colorScheme.onSurface.copy(alpha = 0.08f)
    Canvas(modifier.size(size)) {
        val w = stroke.toPx()
        val arc = Size(this.size.width - w * 2, this.size.height - w * 2)
        val topLeft = Offset(w, w)
        drawArc(track, 135f, 270f, false, topLeft, arc, style = Stroke(w, cap = StrokeCap.Round))
        if (fraction != null && animated > 0f) {
            drawArc(color, 135f, 270f * animated, false, topLeft, arc, alpha = 0.18f, style = Stroke(w * 2.2f, cap = StrokeCap.Round))
            drawArc(Brush.sweepGradient(listOf(color.copy(alpha = 0.6f), color, color.copy(alpha = 0.6f))), 135f, 270f * animated, false, topLeft, arc,
                style = Stroke(w, cap = StrokeCap.Round))
        }
        val inner = this.size.minDimension / 2 - w * 2.6f
        val dots = 28
        for (i in 0 until dots) {
            val a = Math.toRadians(i * 360.0 / dots)
            drawCircle(color.copy(alpha = 0.25f), 0.9.dp.toPx(), Offset(center.x + inner * kotlin.math.cos(a).toFloat(), center.y + inner * kotlin.math.sin(a).toFloat()))
        }
    }
}

/**
 * Temperature bar from cold to hot (cyan → violet → amber → rose) with a white marker at [celsius] on a 0–100 °C
 * scale. Null = no reading (no marker).
 */
@Composable
fun TempBar(celsius: Double?, modifier: Modifier = Modifier) {
    val target = ((celsius ?: 0.0) / 100.0).toFloat().coerceIn(0f, 1f)
    val pos by animateFloatAsState(target, tween(700), label = "temp")
    Canvas(modifier.fillMaxWidth().height(16.dp)) {
        val h = 8.dp.toPx(); val top = (size.height - h) / 2
        drawRoundRect(Brush.horizontalGradient(listOf(Tokens.cyan, Tokens.violetLight, Color(0xFFFBBF24), Color(0xFFFB7185))),
            Offset(0f, top), Size(size.width, h), CornerRadius(h / 2))
        if (celsius != null) {
            val x = size.width * pos
            val mw = 4.dp.toPx()
            drawRoundRect(Color.White.copy(alpha = 0.35f), Offset(x - mw, 0f), Size(mw * 2, size.height), CornerRadius(mw))
            drawRoundRect(Color.White, Offset(x - mw / 2, 0f), Size(mw, size.height), CornerRadius(mw / 2))
        }
    }
}

/**
 * Aurora's small aura for the Home widget: a spinning ring of her three colours around a glowing core, and a thin
 * counter-rotating arc. [spinMs] sets the speed (faster while she listens or thinks); with the HUD effects off it
 * is drawn still.
 */
@Composable
fun AuroraMiniOrb(main: Color, light: Color, third: Color, modifier: Modifier = Modifier, size: Dp = 52.dp, spinMs: Int = 9000, breathe: Boolean = false) {
    val effects = LocalHudEffects.current
    val t = rememberInfiniteTransition(label = "miniOrb")
    val spin by t.animateFloat(0f, 360f, infiniteRepeatable(tween(spinMs, easing = LinearEasing)), label = "spin")
    val pulse by t.animateFloat(0.94f, 1.06f, infiniteRepeatable(tween(900), RepeatMode.Reverse), label = "pulse")
    val angle = if (effects) spin else 0f
    val scale = if (effects && breathe) pulse else 1f
    Box(modifier.size(size), contentAlignment = Alignment.Center) {
        Canvas(Modifier.size(size)) {
            val r = this.size.minDimension / 2 * scale
            // Outer ring of colour (a soft sweep), turning.
            rotate(angle) {
                drawCircle(Brush.sweepGradient(listOf(main, light, third, main), center), r * 0.98f, alpha = 0.55f)
                drawCircle(Brush.sweepGradient(listOf(main, light, third, main), center), r * 0.86f)
            }
            // Core: white highlight to the top left, then light, main and a dark rim.
            drawCircle(main, r * 0.74f, alpha = 0.6f)
            drawCircle(Brush.radialGradient(listOf(Color.White, light, main, Color(0xFF0A0820)),
                center = Offset(center.x - r * 0.22f, center.y - r * 0.28f), radius = r * 0.9f), r * 0.66f)
            // Thin arc turning the other way.
            rotate(-angle * 0.65f) {
                drawArc(light, -90f, 90f, false, Offset(center.x - r * 1.04f, center.y - r * 1.04f), Size(r * 2.08f, r * 2.08f), style = Stroke(1.5.dp.toPx(), cap = StrokeCap.Round))
                drawArc(third.copy(alpha = 0.6f), 0f, 70f, false, Offset(center.x - r * 1.04f, center.y - r * 1.04f), Size(r * 2.08f, r * 2.08f), style = Stroke(1.5.dp.toPx(), cap = StrokeCap.Round))
            }
        }
    }
}
