package com.pcc.app.ui.components

import androidx.compose.foundation.Canvas
import androidx.compose.runtime.Stable
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.Tokens

/**
 * Live audio levels of a mixer, with meter ballistics: the bar jumps up at once and falls back smoothly, the peak
 * marker holds for a moment, and a short history feeds the wave meter. Fed by [push] (about 12 times a second);
 * the meters read it only while drawing, so a new frame redraws them without recomposing anything.
 */
@Stable
class MixerLevels(val channels: List<String>, historySize: Int = 48) {
    private val level = FloatArray(channels.size)
    private val peak = FloatArray(channels.size)
    private val peakAt = LongArray(channels.size)
    private val history = Array(channels.size) { FloatArray(historySize) }
    private var head = 0
    /** Changes with every frame; read it in draw code to redraw on new levels. */
    val frame = mutableLongStateOf(0L)

    fun push(levels: Map<String, Float>, now: Long = System.currentTimeMillis()) {
        channels.forEachIndexed { i, ch ->
            val v = (levels[ch] ?: 0f).coerceIn(0f, 1f)
            level[i] = maxOf(v, level[i] * 0.72f).let { if (it < 0.004f) 0f else it }
            if (level[i] >= peak[i]) { peak[i] = level[i]; peakAt[i] = now }
            else if (now - peakAt[i] > PEAK_HOLD_MS) peak[i] = maxOf(level[i], peak[i] - 0.04f)
            history[i][head] = v
        }
        head = (head + 1) % history[0].size
        frame.longValue = frame.longValue + 1
    }

    fun level(channel: String): Float = channels.indexOf(channel).let { if (it < 0) 0f else level[it] }
    fun peak(channel: String): Float = channels.indexOf(channel).let { if (it < 0) 0f else peak[it] }

    /** The last samples of [channel], oldest first. */
    fun history(channel: String): FloatArray {
        val i = channels.indexOf(channel)
        val h = if (i < 0) FloatArray(history[0].size) else history[i]
        return FloatArray(h.size) { k -> h[(head + k) % h.size] }
    }

    private companion object { const val PEAK_HOLD_MS = 900L }
}

/** Level scale shared by the meters: perceived loudness grows roughly with the square root of the peak value. */
private fun display(v: Float) = kotlin.math.sqrt(v.coerceIn(0f, 1f))

/**
 * Vertical LED meter, as on a mixer channel: segments light up from the bottom, green-cyan, then violet, then red
 * near the top, with a peak-hold segment. Dimmed while [muted].
 */
fun meterColor(fraction: Float, base: Color): Color = when {
    fraction > 0.92f -> Tokens.danger
    fraction > 0.75f -> Tokens.warn
    else -> base
}

@androidx.compose.runtime.Composable
fun MixerMeter(levels: MixerLevels, channel: String, color: Color, muted: Boolean, modifier: Modifier = Modifier, segments: Int = 18) {
    Canvas(modifier) {
        levels.frame.longValue // redraw on every frame
        val gap = 1.5.dp.toPx()
        val segH = ((size.height - gap * (segments - 1)) / segments).coerceAtLeast(1f)
        val lit = display(levels.level(channel)) * segments
        val peakSeg = (display(levels.peak(channel)) * segments).toInt().coerceAtMost(segments - 1)
        val r = CornerRadius(1.dp.toPx())
        for (k in 0 until segments) {
            val y = size.height - (k + 1) * segH - k * gap
            val f = (k + 0.5f) / segments
            val c = meterColor(f, color)
            val on = k < lit
            val alpha = when { on -> if (muted) 0.35f else 1f; k == peakSeg && levels.peak(channel) > 0.01f -> if (muted) 0.3f else 0.85f; else -> 0.10f }
            drawRoundRect(c.copy(alpha = alpha), Offset(0f, y), Size(size.width, segH), r)
        }
    }
}

/**
 * Wave meter: the channel's recent level as a mirrored waveform scrolling from right to left, newest at the right.
 */
@androidx.compose.runtime.Composable
fun WaveMeter(levels: MixerLevels, channel: String, color: Color, muted: Boolean, modifier: Modifier = Modifier) {
    Canvas(modifier) {
        levels.frame.longValue
        val h = levels.history(channel)
        val mid = size.height / 2
        drawLine(color.copy(alpha = 0.25f), Offset(0f, mid), Offset(size.width, mid), 1f)
        val step = size.width / h.size
        val bar = (step * 0.6f).coerceAtLeast(1f)
        h.forEachIndexed { k, v ->
            val a = display(v) * (mid - 1f)
            if (a < 0.5f) return@forEachIndexed
            val fade = 0.25f + 0.75f * (k + 1f) / h.size
            drawRect(meterColor(display(v), color).copy(alpha = fade * if (muted) 0.35f else 0.9f), Offset(k * step, mid - a), Size(bar, a * 2))
        }
    }
}
