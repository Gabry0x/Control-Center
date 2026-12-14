package com.pcc.app.ui.components

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.jarvis.AuroraSpeech
import kotlinx.coroutines.delay
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.min
import kotlin.math.sin
import kotlin.random.Random

/** What Aurora is doing, as the hologram shows it. */
enum class AuroraMode { STANDBY, AWAKENING, LISTENING, THINKING, SPEAKING, ERROR }

private class Particle(val angle: Float, val radius: Float, val speed: Float, val size: Float, val twinkle: Float)

private val particles = Random(7).let { r ->
    List(72) { Particle(r.nextFloat() * 2 * PI.toFloat(), 0.3f + r.nextFloat() * 0.68f, (0.15f + r.nextFloat() * 0.5f) * if (r.nextBoolean()) 1 else -1, 1f + r.nextFloat() * 2.2f, r.nextFloat() * 6f) }
}

/**
 * Aurora's holographic presence: a luminous core with energy waves, concentric rings, digital ticks and orbiting
 * particles, in neon violet and cyan. [level] is read at every frame (only the drawing is redone, no recomposition):
 * the user's voice while listening, Aurora's own voice while speaking, so waves, core and glow follow the real audio.
 *
 * - STANDBY: small, discreet core that breathes.
 * - AWAKENING: the core expands and the particles converge, as if materializing.
 * - LISTENING: waves and pulses driven by the user's voice.
 * - THINKING: fast rotating rings, particles spiralling, light pulses.
 * - SPEAKING: brightest; core, waves and halo pulse with Aurora's voice.
 */
@Composable
fun AuroraHologram(mode: AuroraMode, level: () -> Float, modifier: Modifier = Modifier) {
    // Frame clock: one value read in the draw phase, so each frame only redraws.
    var time by remember { mutableFloatStateOf(0f) }
    var smooth by remember { mutableFloatStateOf(0f) }
    LaunchedEffect(Unit) {
        var last = 0L
        while (true) withFrameNanos { now ->
            val dt = if (last == 0L) 0f else ((now - last) / 1e9f).coerceAtMost(0.05f)
            last = now
            time += dt
            // Fast attack, slower release: speech peaks are visible without flicker.
            val target = level().coerceIn(0f, 1f)
            smooth += (target - smooth) * (if (target > smooth) 0.45f else 0.12f)
        }
    }
    val presence by animateFloatAsState(
        when (mode) { AuroraMode.STANDBY -> 0.42f; AuroraMode.ERROR -> 0.5f; AuroraMode.AWAKENING -> 1.05f; AuroraMode.LISTENING -> 0.82f; AuroraMode.THINKING -> 0.86f; AuroraMode.SPEAKING -> 1f },
        tween(700, easing = FastOutSlowInEasing), label = "presence")
    val spinSpeed by animateFloatAsState(if (mode == AuroraMode.THINKING) 3.2f else if (mode == AuroraMode.STANDBY) 0.35f else 1f, tween(600), label = "spin")
    val materialize = remember { Animatable(1f) }
    LaunchedEffect(mode) {
        if (mode == AuroraMode.AWAKENING) { materialize.snapTo(0f); materialize.animateTo(1f, tween(1100, easing = FastOutSlowInEasing)) }
    }
    val active = mode != AuroraMode.STANDBY && mode != AuroraMode.ERROR
    val audio = mode == AuroraMode.LISTENING || mode == AuroraMode.SPEAKING

    Canvas(modifier.semantics { contentDescription = "Aurora" }) {
        val t = time
        val lvl = if (audio) smooth else 0f
        val m = materialize.value
        val c = center
        val full = min(size.width, size.height) / 2f
        val r = full * (0.55f + 0.45f * presence) * (0.7f + 0.3f * m)
        val primary = if (mode == AuroraMode.ERROR) Tokens.danger else Tokens.violet
        val breath = 0.5f + 0.5f * sin(t * 1.6f)

        // Halo: the light Aurora casts, stronger with her voice.
        drawCircle(Brush.radialGradient(listOf(primary.copy(alpha = 0.32f + 0.25f * lvl), Tokens.cyan.copy(alpha = 0.06f), Color.Transparent), c, r * (1.05f + 0.15f * lvl)), r * (1.05f + 0.15f * lvl), c)

        val glow = (0.35f + 0.65f * presence) * m
        concentricRings(c, r, t * spinSpeed, glow, primary, active)
        digitalTicks(c, r * 0.97f, t * spinSpeed, glow, lvl)
        if (mode == AuroraMode.THINKING) thinkingPulses(c, r, t)
        particles(c, r, t, mode, m, lvl)
        energyWaves(c, r * 0.34f, t, (if (audio) 0.02f + lvl * 0.16f else 0.012f) * (0.4f + 0.6f * presence), glow)

        // Core: the luminous nucleus.
        val core = r * (0.2f + 0.035f * breath + 0.08f * lvl) * (0.6f + 0.4f * m)
        drawCircle(Brush.radialGradient(listOf(Color.White.copy(alpha = 0.95f), primary.copy(alpha = 0.9f), Tokens.cyan.copy(alpha = 0.25f), Color.Transparent), c, core * 1.9f), core * 1.9f, c)
        drawCircle(Brush.radialGradient(listOf(Color.White, primary.copy(alpha = 0.0f)), c, core), core, c)
        // Holographic scan line across the core.
        val scanY = c.y - core + (t * 0.6f % 1f) * core * 2f
        drawLine(Tokens.cyanLight.copy(alpha = 0.35f * glow), Offset(c.x - core * 1.2f, scanY), Offset(c.x + core * 1.2f, scanY), 1.dp.toPx())
    }
}

private fun DrawScope.concentricRings(c: Offset, r: Float, spin: Float, glow: Float, primary: Color, active: Boolean) {
    val radii = floatArrayOf(0.48f, 0.62f, 0.78f, 0.92f)
    radii.forEachIndexed { i, f ->
        val rr = r * f
        val dir = if (i % 2 == 0) 1f else -1f
        val alpha = glow * (0.55f - i * 0.08f)
        rotate(spin * 22f * dir * (1f + i * 0.35f), c) {
            val sweep = if (active) 250f - i * 30f else 300f
            drawArc(Brush.sweepGradient(listOf(Color.Transparent, primary.copy(alpha = alpha), Tokens.cyan.copy(alpha = alpha), Color.Transparent), c),
                0f, sweep, false, Offset(c.x - rr, c.y - rr), Size(rr * 2, rr * 2), style = Stroke((if (i == 1) 2.5f else 1.4f).dp.toPx(), cap = StrokeCap.Round))
            // Segmented "data" arcs on two rings.
            if (i == 1 || i == 3) for (k in 0 until 6) drawArc(Tokens.cyan.copy(alpha = alpha * 0.9f), k * 60f + 10f, 14f, false,
                Offset(c.x - rr - 5.dp.toPx(), c.y - rr - 5.dp.toPx()), Size((rr + 5.dp.toPx()) * 2, (rr + 5.dp.toPx()) * 2), style = Stroke(3.dp.toPx()))
        }
    }
}

private fun DrawScope.digitalTicks(c: Offset, r: Float, spin: Float, glow: Float, lvl: Float) {
    val n = 72
    rotate(-spin * 8f, c) {
        for (i in 0 until n) {
            val a = i * 2 * PI.toFloat() / n
            val long = i % 6 == 0
            val len = (if (long) 9f else 4f).dp.toPx() * (1f + lvl * (if (long) 1.2f else 0.6f))
            val alpha = glow * (if (long) 0.6f else 0.28f)
            drawLine(Tokens.violetLight.copy(alpha = alpha), Offset(c.x + cos(a) * r, c.y + sin(a) * r), Offset(c.x + cos(a) * (r + len), c.y + sin(a) * (r + len)), 1.2f.dp.toPx())
        }
    }
}

private fun DrawScope.thinkingPulses(c: Offset, r: Float, t: Float) {
    for (i in 0 until 3) {
        val p = (t * 0.9f + i / 3f) % 1f
        drawCircle(Tokens.cyan.copy(alpha = (1f - p) * 0.45f), r * (0.3f + 0.7f * p), c, style = Stroke(2.dp.toPx()))
    }
}

private fun DrawScope.particles(c: Offset, r: Float, t: Float, mode: AuroraMode, m: Float, lvl: Float) {
    val thinking = mode == AuroraMode.THINKING
    for (p in particles) {
        val speed = p.speed * (if (thinking) 2.6f else if (mode == AuroraMode.STANDBY) 0.4f else 1f)
        val a = p.angle + t * speed
        // Thinking: particles spiral inwards and restart outside. Awakening: they converge from far out.
        val spiral = if (thinking) 1f - ((t * 0.25f * kotlin.math.abs(p.speed) + p.twinkle) % 1f) * 0.55f else 1f
        val dist = r * p.radius * spiral * (1f + (1f - m) * 0.9f) * (1f + lvl * 0.12f)
        val tw = 0.5f + 0.5f * sin(t * 3f + p.twinkle)
        val alpha = (0.25f + 0.6f * tw) * m * (if (mode == AuroraMode.STANDBY) 0.5f else 1f)
        val color = if (p.twinkle > 3f) Tokens.cyan else Tokens.violetLight
        drawCircle(color.copy(alpha = alpha.coerceIn(0f, 1f)), p.size.dp.toPx() * (0.8f + 0.5f * lvl), Offset(c.x + cos(a) * dist, c.y + sin(a) * dist))
    }
}

/** Two interleaved closed waves around the core; their amplitude is the voice level. */
private fun DrawScope.energyWaves(c: Offset, base: Float, t: Float, amp: Float, glow: Float) {
    fun wave(phase: Float, harmonics: Int, color: Color, width: Float) {
        val path = Path()
        val steps = 96
        for (i in 0..steps) {
            val a = i * 2 * PI.toFloat() / steps
            val d = base * (1f + amp * (sin(a * harmonics + t * 3.1f + phase) + 0.5f * sin(a * (harmonics + 3) - t * 4.3f + phase)))
            val x = c.x + cos(a) * d
            val y = c.y + sin(a) * d
            if (i == 0) path.moveTo(x, y) else path.lineTo(x, y)
        }
        path.close()
        drawPath(path, color.copy(alpha = color.alpha * 0.25f), style = Stroke(width * 3f))
        drawPath(path, color, style = Stroke(width))
    }
    wave(0f, 5, Tokens.violet.copy(alpha = 0.85f * glow), 2.dp.toPx())
    wave(PI.toFloat() / 3, 7, Tokens.cyan.copy(alpha = 0.75f * glow), 1.5f.dp.toPx())
}

/**
 * The words Aurora is saying, under the hologram: what has been spoken so far, with the word being pronounced
 * highlighted. Long answers scroll to keep the latest line visible. When she's done the text stays, dimmed a little
 * after a few seconds, until the next answer.
 */
@Composable
fun AuroraSpokenText(speech: AuroraSpeech?, modifier: Modifier = Modifier) {
    if (speech == null || speech.text.isBlank()) return
    var rest by remember(speech.id) { mutableStateOf(false) }
    LaunchedEffect(speech.id, speech.finished) { rest = false; if (speech.finished) { delay(4000); rest = true } }
    val alpha by animateFloatAsState(if (rest) 0.6f else 1f, tween(900), label = "restText")
    val scroll = rememberScrollState()
    LaunchedEffect(speech.revealed, speech.id) { scroll.animateScrollTo(scroll.maxValue) }
    val base = MaterialTheme.colorScheme.onSurface
    val text = buildAnnotatedString {
        val shown = speech.text.take(speech.revealed)
        val ws = speech.wordStart.coerceAtMost(shown.length)
        val we = speech.wordEnd.coerceAtMost(shown.length)
        if (!speech.finished && we > ws) {
            withStyle(SpanStyle(color = base.copy(alpha = 0.82f))) { append(shown.substring(0, ws)) }
            withStyle(SpanStyle(color = Tokens.cyanLight, fontWeight = FontWeight.SemiBold, shadow = Shadow(Tokens.cyan.copy(alpha = 0.8f), blurRadius = 14f))) { append(shown.substring(ws, we)) }
            withStyle(SpanStyle(color = base.copy(alpha = 0.82f))) { append(shown.substring(we)) }
        } else withStyle(SpanStyle(color = base.copy(alpha = 0.9f))) { append(shown) }
    }
    Box(modifier.alpha(alpha).verticalScroll(scroll), contentAlignment = Alignment.TopCenter) {
        Text(text, style = MaterialTheme.typography.titleMedium.copy(fontSize = 19.sp, lineHeight = 28.sp, fontWeight = FontWeight.Normal),
            textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth().padding(horizontal = 8.dp))
    }
}
