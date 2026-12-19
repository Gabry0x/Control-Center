package com.pcc.app.ui.components

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectVerticalDragGestures
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.width
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.material3.MaterialTheme
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.Tokens

/**
 * Neon glow behind a component: a soft radial halo of [color] reaching [radius] beyond its bounds.
 * Pure drawing (no blur API), so it is cheap and works on every Android version.
 */
fun Modifier.neonGlow(color: Color, radius: Dp, alpha: Float = 0.45f) = drawBehind {
    val r = size.minDimension / 2 + radius.toPx()
    drawCircle(Brush.radialGradient(listOf(color.copy(alpha = alpha), Color.Transparent), center = center, radius = r), r, center)
}

/** Glowing dot used as the slider thumb: halo, colored ring, white core. */
private fun DrawScope.knob(at: Offset, color: Color, r: Float) {
    drawCircle(Brush.radialGradient(listOf(color.copy(alpha = 0.55f), Color.Transparent), at, r * 2.6f), r * 2.6f, at)
    drawCircle(color, r, at)
    drawCircle(Color.White, r * 0.62f, at)
}

/** Track with a neon fill: a wide faint stroke under the sharp one gives the glow. */
private fun DrawScope.neonTrack(start: Offset, end: Offset, filledTo: Offset, brush: Brush, track: Color, w: Float) {
    drawLine(track, start, end, w, androidx.compose.ui.graphics.StrokeCap.Round)
    drawLine(brush, start, filledTo, w * 3.2f, androidx.compose.ui.graphics.StrokeCap.Round, alpha = 0.18f)
    drawLine(brush, start, filledTo, w, androidx.compose.ui.graphics.StrokeCap.Round)
}

/**
 * Thin horizontal slider in the reference style: violet→cyan gradient fill, glowing thumb. The value follows the
 * finger; [onValueChangeFinished] fires when it is lifted (so commands are sent once, not on every step).
 */
@Composable
fun NeonSlider(
    value: Float, onValueChange: (Float) -> Unit, onValueChangeFinished: () -> Unit, label: String,
    modifier: Modifier = Modifier, colors: List<Color> = listOf(Tokens.violet, Tokens.cyan), showThumb: Boolean = true,
) {
    val track = MaterialTheme.colorScheme.surfaceVariant
    val change by rememberUpdatedState(onValueChange)
    val finish by rememberUpdatedState(onValueChangeFinished)
    var dragging by remember { mutableStateOf(false) }
    Canvas(
        modifier.fillMaxWidth().height(28.dp)
            .pointerInput(Unit) {
                detectTapGestures { change((it.x / size.width).coerceIn(0f, 1f)); finish() }
            }
            .pointerInput(Unit) {
                detectHorizontalDragGestures(
                    onDragStart = { dragging = true; change((it.x / size.width).coerceIn(0f, 1f)) },
                    onDragEnd = { dragging = false; finish() },
                    onDragCancel = { dragging = false; finish() },
                ) { c, _ -> c.consume(); change((c.position.x / size.width).coerceIn(0f, 1f)) }
            }
            .semantics {
                contentDescription = label
                progressBarRangeInfo = ProgressBarRangeInfo(value, 0f..1f)
                setProgress { v -> change(v.coerceIn(0f, 1f)); finish(); true }
            },
    ) {
        val w = 4.dp.toPx()
        val r = (if (dragging) 8.dp else 6.dp).toPx()
        val y = size.height / 2
        val x0 = r; val x1 = size.width - r
        val x = x0 + (x1 - x0) * value.coerceIn(0f, 1f)
        neonTrack(Offset(x0, y), Offset(x1, y), Offset(x, y), Brush.horizontalGradient(colors, startX = x0, endX = x1), track, w)
        if (showThumb) knob(Offset(x, y), colors.last(), r)
    }
}

/**
 * Vertical fader for the mixer, as in the reference equalizer: thin track, gradient fill from the bottom,
 * glowing knob. [muted] greys it out.
 */
@Composable
fun NeonFader(
    value: Float, onValueChange: (Float) -> Unit, onValueChangeFinished: () -> Unit, label: String,
    modifier: Modifier = Modifier, color: Color = Tokens.violet, muted: Boolean = false,
    /** Mixer look (Home Sonar widget): a wide track that fills with the channel's colour and a flat white cap. */
    wide: Boolean = false,
) {
    val track = MaterialTheme.colorScheme.surfaceVariant
    val change by rememberUpdatedState(onValueChange)
    val finish by rememberUpdatedState(onValueChangeFinished)
    fun valueAt(y: Float, h: Float, pad: Float) = (1f - (y - pad) / (h - 2 * pad)).coerceIn(0f, 1f)
    Canvas(
        modifier.width(36.dp).fillMaxHeight()
            .pointerInput(Unit) {
                val pad = 10.dp.toPx()
                detectTapGestures { change(valueAt(it.y, size.height.toFloat(), pad)); finish() }
            }
            .pointerInput(Unit) {
                val pad = 10.dp.toPx()
                detectVerticalDragGestures(
                    onDragStart = { change(valueAt(it.y, size.height.toFloat(), pad)) },
                    onDragEnd = { finish() }, onDragCancel = { finish() },
                ) { c, _ -> c.consume(); change(valueAt(c.position.y, size.height.toFloat(), pad)) }
            }
            .semantics {
                contentDescription = label
                progressBarRangeInfo = ProgressBarRangeInfo(value, 0f..1f)
                setProgress { v -> change(v.coerceIn(0f, 1f)); finish(); true }
            },
    ) {
        val pad = 10.dp.toPx()
        val w = 4.dp.toPx()
        val x = size.width / 2
        val top = pad; val bottom = size.height - pad
        val y = bottom - (bottom - top) * value.coerceIn(0f, 1f)
        val c = if (muted) Tokens.muted else color
        if (wide) {
            val tw = 10.dp.toPx(); val r = androidx.compose.ui.geometry.CornerRadius(tw / 2)
            drawRoundRect(Color.White.copy(alpha = 0.08f), Offset(x - tw / 2, top), androidx.compose.ui.geometry.Size(tw, bottom - top), r)
            drawRoundRect(Brush.verticalGradient(listOf(c.copy(alpha = 0.5f), c), startY = bottom, endY = y), Offset(x - tw / 2, y),
                androidx.compose.ui.geometry.Size(tw, bottom - y), r, alpha = if (muted) 0.35f else 1f)
            val kw = 20.dp.toPx(); val kh = 10.dp.toPx()
            drawRoundRect(c.copy(alpha = 0.35f), Offset(x - kw / 2 - 2.dp.toPx(), y - kh / 2 - 2.dp.toPx()), androidx.compose.ui.geometry.Size(kw + 4.dp.toPx(), kh + 4.dp.toPx()), androidx.compose.ui.geometry.CornerRadius(5.dp.toPx()))
            drawRoundRect(Color.White, Offset(x - kw / 2, y - kh / 2), androidx.compose.ui.geometry.Size(kw, kh), androidx.compose.ui.geometry.CornerRadius(3.dp.toPx()))
            return@Canvas
        }
        val brush = if (muted) Brush.verticalGradient(listOf(c, c)) else Brush.verticalGradient(listOf(c, Tokens.cyan), startY = bottom, endY = top)
        neonTrack(Offset(x, bottom), Offset(x, top), Offset(x, y), brush, track, w)
        knob(Offset(x, y), c, 6.dp.toPx())
    }
}

/** Small rounded bar used where a non-interactive progress is shown (same look as the sliders). */
@Composable
fun NeonProgress(fraction: Float, modifier: Modifier = Modifier, colors: List<Color> = listOf(Tokens.violet, Tokens.cyan)) {
    val track = MaterialTheme.colorScheme.surfaceVariant
    Canvas(modifier.fillMaxWidth().height(12.dp)) {
        val w = 4.dp.toPx(); val y = size.height / 2
        neonTrack(Offset(w, y), Offset(size.width - w, y), Offset(w + (size.width - 2 * w) * fraction.coerceIn(0f, 1f), y),
            Brush.horizontalGradient(colors), track, w)
    }
}

