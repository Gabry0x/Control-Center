package com.pcc.app.ui.components

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material.icons.rounded.MicOff
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.TileMode
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.core.jarvis.AuroraSpeech
import kotlinx.coroutines.delay
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin
import kotlin.random.Random

/** What Aurora is doing, as the hologram shows it. */
enum class AuroraMode { STANDBY, AWAKENING, LISTENING, THINKING, SPEAKING, ERROR }

/** Aurora's three light colours in each state. They blend into each other when the state changes. */
data class AuroraColors(val main: Color, val light: Color, val third: Color)

fun AuroraMode.colors(): AuroraColors = when (this) {
    AuroraMode.STANDBY -> AuroraColors(Color(0xFF7C5CFF), Color(0xFFA78BFA), Color(0xFF4C3AD6))
    AuroraMode.AWAKENING -> AuroraColors(Color(0xFF67E8F9), Color(0xFFC4B5FD), Color(0xFFF0ABFC))
    AuroraMode.LISTENING -> AuroraColors(Color(0xFF22D3EE), Color(0xFF67E8F9), Color(0xFF8B5CF6))
    AuroraMode.THINKING -> AuroraColors(Color(0xFFA855F7), Color(0xFFE879F9), Color(0xFF22D3EE))
    AuroraMode.SPEAKING -> AuroraColors(Color(0xFF22D3EE), Color(0xFFA78BFA), Color(0xFFF472B6))
    AuroraMode.ERROR -> AuroraColors(Color(0xFFFB7185), Color(0xFFFBBF24), Color(0xFF9F1239))
}

/** Colour of the state's label and pill: light enough to read on the dark background. */
fun AuroraMode.accent(): Color = when (this) {
    AuroraMode.LISTENING, AuroraMode.AWAKENING -> Color(0xFF67E8F9)
    AuroraMode.THINKING -> Color(0xFFE9B6FF)
    AuroraMode.ERROR -> Color(0xFFFDA4AF)
    else -> Color(0xFFC4B5FD)
}

private class Particle(val angle: Float, val radius: Float, val speed: Float, val size: Float, val twinkle: Float)

private val particles = Random(7).let { r ->
    List(90) { Particle(r.nextFloat() * TAU, 0.28f + r.nextFloat() * 0.7f, (0.15f + r.nextFloat() * 0.5f) * if (r.nextBoolean()) 1 else -1, 0.8f + r.nextFloat() * 2f, r.nextFloat() * 6f) }
}

private const val TAU = (2 * PI).toFloat()
private fun deg(rad: Float) = rad * 180f / PI.toFloat()

/**
 * Aurora's holographic presence, in the colours of a northern aurora. [level] is read at every frame (only the drawing
 * is redone, no recomposition): the user's voice while listening, Aurora's own voice while speaking.
 *
 * - A plasma core with currents of light moving inside and a glass highlight.
 * - Three translucent aurora veils around it that melt into each other and swell with the voice.
 * - Three tilted gyroscope orbits with a comet each: they tilt and speed up while she thinks.
 * - A crown of fine ticks that becomes a voice equalizer, two spinning arcs, and stardust.
 *
 * Each state has its colours (listening cyan, thinking violet-magenta, speaking the full spectrum, error rose) and
 * they fade into each other. STANDBY is small and breathes; AWAKENING sends a shockwave and gathers the stardust;
 * LISTENING draws the dust inwards; SPEAKING sends it outwards; THINKING spirals it in.
 */
@Composable
fun AuroraHologram(mode: AuroraMode, level: () -> Float, modifier: Modifier = Modifier) {
    val presence by animateFloatAsState(
        when (mode) { AuroraMode.STANDBY -> 0.5f; AuroraMode.ERROR -> 0.6f; AuroraMode.AWAKENING -> 1.05f; AuroraMode.LISTENING -> 0.86f; AuroraMode.THINKING -> 0.88f; AuroraMode.SPEAKING -> 1f },
        tween(700, easing = FastOutSlowInEasing), label = "presence")
    val tilt by animateFloatAsState(
        when (mode) { AuroraMode.STANDBY -> 0.12f; AuroraMode.AWAKENING -> 0.5f; AuroraMode.LISTENING -> 0.35f; AuroraMode.THINKING -> 0.78f; AuroraMode.SPEAKING -> 0.42f; AuroraMode.ERROR -> 0.2f },
        tween(1000, easing = FastOutSlowInEasing), label = "tilt")
    val spin by animateFloatAsState(
        when (mode) { AuroraMode.STANDBY -> 0.3f; AuroraMode.AWAKENING -> 1.6f; AuroraMode.LISTENING -> 0.9f; AuroraMode.THINKING -> 2.8f; AuroraMode.SPEAKING -> 1.1f; AuroraMode.ERROR -> 0.15f },
        tween(800), label = "spin")
    val palette = mode.colors()
    val c1 by animateColorAsState(palette.main, tween(900), label = "c1")
    val c2 by animateColorAsState(palette.light, tween(900), label = "c2")
    val c3 by animateColorAsState(palette.third, tween(900), label = "c3")

    // Frame clock: values read in the draw phase, so each frame only redraws. The rotation is integrated, so a change
    // of speed never makes the rings jump.
    var time by remember { mutableFloatStateOf(0f) }
    var phase by remember { mutableFloatStateOf(0f) }
    var smooth by remember { mutableFloatStateOf(0f) }
    val spinNow by rememberUpdatedState(spin)
    LaunchedEffect(Unit) {
        var last = 0L
        while (true) withFrameNanos { now ->
            val dt = if (last == 0L) 0f else ((now - last) / 1e9f).coerceAtMost(0.05f)
            last = now
            time += dt
            phase += dt * spinNow
            // Fast attack, slower release: speech peaks are visible without flicker.
            val target = level().coerceIn(0f, 1f)
            smooth += (target - smooth) * (if (target > smooth) 0.45f else 0.12f)
        }
    }
    val materialize = remember { Animatable(1f) }
    LaunchedEffect(mode) {
        if (mode == AuroraMode.AWAKENING) { materialize.snapTo(0f); materialize.animateTo(1f, tween(1100, easing = FastOutSlowInEasing)) }
    }
    val audio = mode == AuroraMode.LISTENING || mode == AuroraMode.SPEAKING

    Canvas(modifier.semantics { contentDescription = "Aurora" }) {
        val t = time
        val ph = phase
        val lvl = if (audio) smooth else 0f
        val m = materialize.value
        // One drawing unit: 1 dp on a phone-sized hologram, a little more on a tablet or a big window.
        val u = (min(size.width, size.height) / 360.dp.toPx()).coerceIn(0.75f, 1.6f) * density
        val glitch = if (mode == AuroraMode.ERROR && sin(t * 23f) > 0.93f) 2.5f * u else 0f
        val c = Offset(center.x + glitch, center.y)
        val full = min(size.width, size.height) / 2f
        val r = full * (0.55f + 0.4f * presence) * (0.7f + 0.3f * m)
        val glow = (0.35f + 0.65f * presence) * m
        val breath = 0.5f + 0.5f * sin(t * 1.5f)

        // Halo: the light Aurora casts, stronger with the voice.
        val hr = r * (1.08f + 0.18f * lvl)
        drawCircle(Brush.radialGradient(0f to c1.copy(alpha = 0.34f + 0.25f * lvl), 0.45f to c3.copy(alpha = 0.12f + 0.08f * lvl), 1f to Color.Transparent, center = c, radius = hr), hr, c)

        crown(c, r * 0.93f, t, ph, lvl, glow, c1, c2, u)
        spinningArcs(c, r, ph, glow, c1, c2, u)
        gyroscope(c, r, t, ph, tilt, glow, c1, c2, c3, u)
        if (mode == AuroraMode.THINKING) for (i in 0 until 3) {
            val p = (t * 0.8f + i / 3f) % 1f
            drawCircle(c2.copy(alpha = (1f - p) * 0.4f), r * (0.28f + 0.7f * p), c, style = Stroke(1.5f * u), blendMode = BlendMode.Plus)
        }
        if (m < 1f) drawCircle(c1.copy(alpha = (1f - m) * 0.8f), r * (0.2f + m * 1.1f), c, style = Stroke((3f * (1f - m) + 0.5f) * u), blendMode = BlendMode.Plus)
        stardust(c, r, t, mode, m, lvl, c1, c2, c3, u)
        val amp = (if (audio) 0.04f + lvl * 0.2f else if (mode == AuroraMode.THINKING) 0.05f else 0.025f) * (0.4f + 0.6f * presence)
        veils(c, r * 0.34f, t, amp, lvl, glow, c1, c2, c3, u)
        plasmaCore(c, r * (0.19f + 0.03f * breath + 0.07f * lvl) * (0.6f + 0.4f * m), t, glow, c1, c2, c3, u)
    }
}

/** Fine ticks all around; with the voice they grow into the bars of an equalizer. */
private fun DrawScope.crown(c: Offset, cr: Float, t: Float, ph: Float, lvl: Float, glow: Float, c1: Color, c2: Color, u: Float) {
    val n = 96
    for (i in 0 until n) {
        val a = i.toFloat() / n * TAU - ph * 0.05f
        val spec = lvl * (0.5f + 0.5f * sin(i * 0.71f + t * 8f)) * (0.5f + 0.5f * sin(i * 0.23f - t * 5f))
        val major = i % 24 == 0
        val len = ((if (major) 9f else 3f) + spec * 26f) * u
        val alpha = (if (major) 0.55f else 0.2f + spec * 0.9f) * glow
        drawLine((if (i % 2 == 1) c2 else c1).copy(alpha = alpha.coerceIn(0f, 1f)), Offset(c.x + cos(a) * cr, c.y + sin(a) * cr),
            Offset(c.x + cos(a) * (cr + len), c.y + sin(a) * (cr + len)), (if (major) 1.4f else 1.1f) * u, blendMode = BlendMode.Plus)
    }
    drawCircle(c2.copy(alpha = 0.1f * glow), cr - 4f * u, c, style = Stroke(u), blendMode = BlendMode.Plus)
}

/** Two arcs that fade along their length and spin in opposite directions, each with four data marks. */
private fun DrawScope.spinningArcs(c: Offset, r: Float, ph: Float, glow: Float, c1: Color, c2: Color, u: Float) {
    listOf(Triple(0.8f, 1f, 200f), Triple(0.87f, -1f, 140f)).forEachIndexed { i, (f, dir, sweep) ->
        val col = if (i == 0) c1 else c2
        val rr = r * f
        rotate(deg(ph * 0.35f * dir * (1f + i * 0.4f) + i), c) {
            val end = sweep / 360f
            drawArc(Brush.sweepGradient(0f to Color.Transparent, end to col.copy(alpha = 0.55f * glow), (end + 0.002f) to Color.Transparent, 1f to Color.Transparent, center = c),
                0f, sweep, false, Offset(c.x - rr, c.y - rr), Size(rr * 2, rr * 2), style = Stroke((if (i == 0) 1.6f else 1f) * u, cap = StrokeCap.Round), blendMode = BlendMode.Plus)
            val ro = rr + 5f * u
            for (q in 0 until 4) drawArc(col.copy(alpha = 0.45f * glow), q * 90f + 17f, 10.3f, false, Offset(c.x - ro, c.y - ro), Size(ro * 2, ro * 2),
                style = Stroke(2.6f * u), blendMode = BlendMode.Plus)
        }
    }
}

/** Three orbits seen in perspective, each with a comet and its tail. */
private fun DrawScope.gyroscope(c: Offset, r: Float, t: Float, ph: Float, tilt: Float, glow: Float, c1: Color, c2: Color, c3: Color, u: Float) {
    for (i in 0 until 3) {
        val rr = r * (0.56f + i * 0.11f)
        val dir = if (i % 2 == 1) -1f else 1f
        val sq = (1f - tilt * (0.55f + 0.45f * sin(t * 0.4f + i * 2.1f))).coerceAtLeast(0.18f)
        withTransform({ rotate(deg(i * 1.05f + ph * 0.12f * dir), c); scale(1f, sq, c) }) {
            drawCircle((if (i == 1) c2 else c1).copy(alpha = 0.22f * glow), rr, c, style = Stroke(u / max(0.4f, sq)), blendMode = BlendMode.Plus)
            val head = ph * (0.9f + i * 0.35f) * dir + i * 2f
            val tail = if (i == 2) c3 else c2
            for (j in 0 until 26) {
                val a = head - dir * j * 0.045f
                val f = 1f - j / 26f
                drawCircle((if (j < 2) Color.White else tail).copy(alpha = (f * f * 0.9f * glow).coerceIn(0f, 1f)), (2.4f - j * 0.07f) * u / max(0.6f, sq),
                    Offset(c.x + cos(a) * rr, c.y + sin(a) * rr), blendMode = BlendMode.Plus)
            }
        }
    }
}

private fun DrawScope.stardust(c: Offset, r: Float, t: Float, mode: AuroraMode, m: Float, lvl: Float, c1: Color, c2: Color, c3: Color, u: Float) {
    for (p in particles) {
        val speed = abs(p.speed)
        val a = p.angle + t * p.speed * (if (mode == AuroraMode.THINKING) 2.4f else if (mode == AuroraMode.STANDBY) 0.35f else 1f)
        val d = when (mode) {
            // Listening: the dust flows in towards her; speaking: it flows out; thinking: it spirals in.
            AuroraMode.LISTENING -> 0.28f + ((p.radius - 0.28f + 1f - (t * 0.12f * speed + p.twinkle) % 1f) % 0.7f)
            AuroraMode.SPEAKING -> 0.28f + ((p.radius - 0.28f + (t * 0.1f * speed + p.twinkle) % 1f) % 0.7f)
            AuroraMode.THINKING -> p.radius * (1f - ((t * 0.25f * speed + p.twinkle) % 1f) * 0.55f)
            else -> p.radius
        }
        val dist = r * d * (1f + (1f - m) * 0.9f) * (1f + lvl * 0.1f)
        val tw = 0.5f + 0.5f * sin(t * 3f + p.twinkle)
        val alpha = ((0.2f + 0.65f * tw) * m * (if (mode == AuroraMode.STANDBY) 0.45f else 1f) * min(1f, (1f - d) * 3f + 0.2f)).coerceIn(0f, 1f)
        val col = if (p.twinkle > 4f) c3 else if (p.twinkle > 2f) c2 else c1
        val at = Offset(c.x + cos(a) * dist, c.y + sin(a) * dist)
        val sz = p.size * (0.8f + 0.5f * lvl) * u
        drawCircle(col.copy(alpha = alpha * 0.25f), sz * 2.6f, at, blendMode = BlendMode.Plus)
        drawCircle(col.copy(alpha = alpha), sz * 0.7f, at, blendMode = BlendMode.Plus)
    }
}

/** Three closed, translucent veils around the core: where they overlap the light adds up. */
private fun DrawScope.veils(c: Offset, base: Float, t: Float, amp: Float, lvl: Float, glow: Float, c1: Color, c2: Color, c3: Color, u: Float) {
    listOf(c1, c2, c3).forEachIndexed { i, col ->
        val h = 3 + i
        val ph = i * 2.1f
        val sp = floatArrayOf(3.1f, -3.7f, 4.4f)[i]
        val path = Path()
        val steps = 120
        for (s in 0..steps) {
            val a = s.toFloat() / steps * TAU
            val d = base * (1f + amp * (sin(a * h + t * sp + ph) + 0.6f * sin(a * (h + 2) - t * sp * 0.7f + ph * 1.7f)) + i * 0.03f)
            val x = c.x + cos(a) * d
            val y = c.y + sin(a) * d
            if (s == 0) path.moveTo(x, y) else path.lineTo(x, y)
        }
        path.close()
        val outer = base * (1.25f + amp * 2f)
        val inner = base * 0.45f / outer
        val peak = (base * 0.45f + 0.78f * (outer - base * 0.45f)) / outer
        drawPath(path, Brush.radialGradient(0f to Color.Transparent, inner to Color.Transparent, peak to col.copy(alpha = ((0.11f + 0.16f * lvl) * glow).coerceIn(0f, 1f)), 1f to Color.Transparent,
            center = c, radius = outer), blendMode = BlendMode.Plus)
        val line = ((0.5f + 0.35f * lvl) * glow).coerceIn(0f, 1f)
        drawPath(path, col.copy(alpha = line * 0.25f), style = Stroke((4f + 4f * lvl) * u), blendMode = BlendMode.Plus)
        drawPath(path, col.copy(alpha = line), style = Stroke(1.2f * u), blendMode = BlendMode.Plus)
    }
}

/** The luminous nucleus: white heart, coloured currents moving inside, a glass rim and a highlight. */
private fun DrawScope.plasmaCore(c: Offset, core: Float, t: Float, glow: Float, c1: Color, c2: Color, c3: Color, u: Float) {
    drawCircle(Brush.radialGradient(0f to Color.White.copy(alpha = 0.95f), 0.22f to c2.copy(alpha = 0.6f), 0.55f to c1.copy(alpha = 0.22f), 1f to Color.Transparent, center = c, radius = core * 2f),
        core * 2f, c, blendMode = BlendMode.Plus)
    listOf(c1, c2, c3).forEachIndexed { i, col ->
        val a = t * (0.9f + i * 0.4f) * (if (i % 2 == 1) -1f else 1f) + i * 2.1f
        val s = Offset(c.x + cos(a) * core * 0.42f, c.y + sin(a) * core * 0.42f)
        drawCircle(Brush.radialGradient(listOf(col.copy(alpha = 0.4f), Color.Transparent), s, core * 0.8f), core * 0.8f, s, blendMode = BlendMode.Plus)
    }
    drawCircle(Brush.radialGradient(listOf(Color.White.copy(alpha = 0.9f), Color.Transparent), c, core), core, c, blendMode = BlendMode.Plus)
    val rim = core * 1.25f
    drawArc(Color.White.copy(alpha = 0.18f * glow), 206f, 103f, false, Offset(c.x - rim, c.y - rim), Size(rim * 2, rim * 2), style = Stroke(u))
    val hl = Offset(c.x - core * 0.4f, c.y - core * 0.55f)
    rotate(-34f, hl) {
        drawOval(Color.White.copy(alpha = 0.22f * glow), Offset(hl.x - core * 0.28f, hl.y - core * 0.12f), Size(core * 0.56f, core * 0.24f))
    }
}

/** The state under the hologram, in a pill with a pulsing dot in the state's colour. */
@Composable
fun AuroraStatePill(mode: AuroraMode, label: String, modifier: Modifier = Modifier) {
    val color by animateColorAsState(mode.accent(), tween(600), label = "pill")
    val error = mode == AuroraMode.ERROR
    val pulse = rememberInfiniteTransition(label = "pillPulse")
    val dot by pulse.animateFloat(1f, 0.45f, infiniteRepeatable(tween(700, easing = FastOutSlowInEasing), RepeatMode.Reverse), label = "dot")
    Row(
        modifier.clip(RoundedCornerShape(50))
            .background(if (error) Color(0x1AFB7185) else Color(0x1A7C5CFF))
            .border(1.dp, if (error) Color(0x59FB7185) else Color(0x4DA78BFA), RoundedCornerShape(50))
            .padding(horizontal = 14.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(7.dp).alpha(dot).clip(CircleShape).background(color))
        Spacer(Modifier.width(8.dp))
        Text(label.uppercase(), style = MaterialTheme.typography.labelMedium.copy(letterSpacing = 2.4.sp, fontWeight = FontWeight.Medium), color = color)
    }
}

/** Text that a band of light runs across: what Aurora is doing on the PC while she works. */
@Composable
fun AuroraShimmerText(text: String, modifier: Modifier = Modifier) {
    val run = rememberInfiniteTransition(label = "shimmer")
    val x by run.animateFloat(-400f, 400f, infiniteRepeatable(tween(1800, easing = LinearEasing)), label = "shimmerX")
    val brush = Brush.linearGradient(listOf(Color(0xFFA78BFA), Color(0xFFF0ABFC), Color(0xFF67E8F9), Color(0xFFA78BFA)),
        start = Offset(x, 0f), end = Offset(x + 400f, 0f), tileMode = TileMode.Mirror)
    Text(text, style = MaterialTheme.typography.bodyMedium.copy(brush = brush, fontWeight = FontWeight.Medium), modifier = modifier, textAlign = TextAlign.Center)
}

/** What the user is saying, live, with a blinking caret. */
@Composable
fun AuroraHeardText(text: String?, modifier: Modifier = Modifier, fontSize: TextUnit = 21.sp) {
    val blink = rememberInfiniteTransition(label = "caret")
    val caret by blink.animateFloat(1f, 0f, infiniteRepeatable(tween(530, easing = { if (it < 0.5f) 0f else 1f }), RepeatMode.Reverse), label = "caretAlpha")
    val cyan = Color(0xFF67E8F9)
    val shown = buildAnnotatedString {
        withStyle(SpanStyle(color = Color(0xFFCFFAFE).copy(alpha = if (text == null) 0.6f else 1f))) { append(text ?: "Parla pure…") }
        withStyle(SpanStyle(color = cyan.copy(alpha = caret), fontWeight = FontWeight.Light)) { append(" |") }
    }
    Text(shown, style = MaterialTheme.typography.titleMedium.copy(fontSize = fontSize, lineHeight = fontSize * 1.45f), textAlign = TextAlign.Center, modifier = modifier)
}

/**
 * The round button next to the text field: microphone (violet, cyan while listening) or stop (rose) while Aurora is
 * busy, with a soft halo of its own colour.
 */
@Composable
fun AuroraMicButton(listening: Boolean, busy: Boolean, enabled: Boolean, onClick: () -> Unit, modifier: Modifier = Modifier) {
    val (a, b) = when {
        busy -> Color(0xFFFB7185) to Color(0xFFE11D48)
        listening -> Color(0xFF22D3EE) to Color(0xFF0891B2)
        else -> Color(0xFF8B5CF6) to Color(0xFF6D28D9)
    }
    val top by animateColorAsState(a, tween(400), label = "micA")
    val bottom by animateColorAsState(b, tween(400), label = "micB")
    Box(
        modifier.size(58.dp)
            .drawBehind {
                if (enabled) {
                    drawCircle(Brush.radialGradient(listOf(top.copy(alpha = 0.45f), Color.Transparent), center, size.minDimension * 0.9f), size.minDimension * 0.9f)
                    drawCircle(top.copy(alpha = 0.14f), size.minDimension / 2f + 6.dp.toPx())
                }
            }
            .clip(CircleShape)
            .background(if (enabled) Brush.linearGradient(listOf(top, bottom)) else Brush.linearGradient(listOf(Color(0xFF26262F), Color(0xFF26262F))))
            .clickable(enabled = enabled, role = Role.Button, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Icon(
            when { busy -> Icons.Rounded.Stop; enabled -> Icons.Rounded.Mic; else -> Icons.Rounded.MicOff },
            when { busy -> "Ferma Aurora"; listening -> "Smetti di ascoltare"; else -> "Parla con Aurora" },
            tint = Color.White,
        )
    }
}

/**
 * The words Aurora is saying, under the hologram: what has been spoken so far, with the word being pronounced
 * highlighted. Long answers scroll to keep the latest line visible. When she's done the text stays, dimmed a little
 * after a few seconds, until the next answer.
 */
@Composable
fun AuroraSpokenText(speech: AuroraSpeech?, modifier: Modifier = Modifier, fontSize: TextUnit = 19.sp) {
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
            withStyle(SpanStyle(color = Color(0xFFA5F3FC), fontWeight = FontWeight.Medium, shadow = Shadow(Color(0xFF22D3EE).copy(alpha = 0.85f), blurRadius = 18f))) { append(shown.substring(ws, we)) }
            withStyle(SpanStyle(color = base.copy(alpha = 0.82f))) { append(shown.substring(we)) }
        } else withStyle(SpanStyle(color = base.copy(alpha = 0.9f))) { append(shown) }
    }
    Box(modifier.alpha(alpha).verticalScroll(scroll), contentAlignment = Alignment.TopCenter) {
        Text(text, style = MaterialTheme.typography.titleMedium.copy(fontSize = fontSize, lineHeight = fontSize * 1.48f, fontWeight = FontWeight.Normal),
            textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth().padding(horizontal = 8.dp))
    }
}
