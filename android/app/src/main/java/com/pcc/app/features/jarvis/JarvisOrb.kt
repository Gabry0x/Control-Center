package com.pcc.app.features.jarvis

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.jarvis.JarvisPhase
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.sin

internal fun JarvisPhase.color(): Color = when (this) {
    JarvisPhase.STANDBY -> Tokens.violet
    JarvisPhase.LISTENING -> Tokens.cyan
    JarvisPhase.THINKING -> Tokens.violetLight
    JarvisPhase.EXECUTING -> Tokens.cyanLight
    JarvisPhase.SPEAKING -> Tokens.violet
    JarvisPhase.INTERRUPTED -> Tokens.cyan
    JarvisPhase.ERROR -> Tokens.danger
}

internal fun JarvisPhase.label(): String = when (this) {
    JarvisPhase.STANDBY -> "In attesa di \"Jarvis, wake up\""
    JarvisPhase.LISTENING -> "Ti ascolto…"
    JarvisPhase.THINKING -> "Sto pensando…"
    JarvisPhase.EXECUTING -> "Sto eseguendo…"
    JarvisPhase.SPEAKING -> "Sto parlando…"
    JarvisPhase.INTERRUPTED -> "Interrotto, ti ascolto…"
    JarvisPhase.ERROR -> "Si è verificato un problema"
}

/** Short Italian description of a state, for the home card. */
fun phaseLabel(phase: JarvisPhase): String = phase.label()

/**
 * The animated core of JARVIS. One infinite transition drives everything (cheap: only the draw phase reruns);
 * each state has its own, recognizable motion.
 */
@Composable
fun JarvisOrb(phase: JarvisPhase, modifier: Modifier = Modifier, size: Dp = 220.dp) {
    val color by animateColorAsState(phase.color(), tween(500), label = "orbColor")
    val t = rememberInfiniteTransition(label = "orb")
    val spin by t.animateFloat(0f, 360f, infiniteRepeatable(tween(if (phase == JarvisPhase.EXECUTING) 1100 else 2600, easing = LinearEasing)), label = "spin")
    val phaseT by t.animateFloat(0f, 1f, infiniteRepeatable(tween(1800, easing = LinearEasing)), label = "wave")
    val breath by t.animateFloat(0f, 1f, infiniteRepeatable(tween(if (phase == JarvisPhase.STANDBY || phase == JarvisPhase.ERROR) 2400 else 700), RepeatMode.Reverse), label = "breath")

    Canvas(modifier.size(size).semantics { contentDescription = "JARVIS: ${phase.label()}" }) {
        val c = center
        val r = this.size.minDimension / 2
        val core = r * 0.42f * (1f + 0.05f * breath)

        // Halo
        drawCircle(Brush.radialGradient(listOf(color.copy(alpha = 0.35f), Color.Transparent), c, r), r, c)

        when (phase) {
            JarvisPhase.LISTENING, JarvisPhase.INTERRUPTED -> for (i in 0 until 3) {                 // ripples moving outwards
                val p = (phaseT + i / 3f) % 1f
                drawCircle(color.copy(alpha = (1f - p) * 0.6f), core + (r * 0.95f - core) * p, c, style = Stroke(3.dp.toPx()))
            }
            JarvisPhase.THINKING -> rotate(spin, c) {                           // sweeping arc
                drawArc(Brush.sweepGradient(listOf(Color.Transparent, Tokens.violet, Tokens.cyan), c), 0f, 300f, false,
                    Offset(c.x - r * 0.72f, c.y - r * 0.72f), Size(r * 1.44f, r * 1.44f), style = Stroke(6.dp.toPx(), cap = StrokeCap.Round))
            }
            JarvisPhase.EXECUTING -> {                                           // fast dashed ring + orbiting dots
                rotate(spin, c) {
                    drawCircle(color.copy(alpha = 0.8f), r * 0.74f, c, style = Stroke(3.dp.toPx(), pathEffect = PathEffect.dashPathEffect(floatArrayOf(18f, 14f))))
                }
                for (i in 0 until 3) {
                    val a = (spin * 1.6f + i * 120f) * (PI / 180).toFloat()
                    drawCircle(Tokens.cyan, 5.dp.toPx(), Offset(c.x + cos(a) * r * 0.86f, c.y + sin(a) * r * 0.86f))
                }
            }
            JarvisPhase.SPEAKING -> {                                            // audio bars around the core
                val bars = 36
                for (i in 0 until bars) {
                    val a = (i * 360f / bars) * (PI / 180).toFloat()
                    val amp = 0.35f + 0.65f * (0.5f + 0.5f * sin(phaseT * 2 * PI.toFloat() * 2 + i * 0.9f)) * (0.6f + 0.4f * breath)
                    val start = core + 8.dp.toPx()
                    val end = start + r * 0.38f * amp
                    drawLine(Brush.linearGradient(listOf(Tokens.violet, Tokens.cyan)), Offset(c.x + cos(a) * start, c.y + sin(a) * start),
                        Offset(c.x + cos(a) * end, c.y + sin(a) * end), 4.dp.toPx(), StrokeCap.Round)
                }
            }
            JarvisPhase.STANDBY, JarvisPhase.ERROR -> drawCircle(color.copy(alpha = 0.25f + 0.25f * breath), r * 0.72f, c, style = Stroke(2.dp.toPx()))
        }

        // Core: glowing sphere
        drawCircle(Brush.radialGradient(listOf(Color.White.copy(alpha = 0.9f), color, color.copy(alpha = 0.2f)), Offset(c.x - core * 0.3f, c.y - core * 0.3f), core * 1.4f), core, c)
        drawCircle(color.copy(alpha = 0.6f), core, c, style = Stroke(2.dp.toPx()))
    }
}
