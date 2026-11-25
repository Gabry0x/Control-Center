package com.pcc.app.ui.components

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.app.ui.theme.LocalHudEffects
import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.delay
import androidx.compose.runtime.mutableStateOf
import java.time.ZonedDateTime

/**
 * A slow clock for HUD animations: milliseconds since it started, updated about [intervalMs] apart (20 fps by
 * default instead of 60) and only while frames are being drawn, so it stops by itself when the app is in the
 * background. Read it only inside draw lambdas: then a tick redraws, it never recomposes. Stays at 0 when the
 * animations are turned off.
 */
@Composable
fun rememberHudClock(enabled: Boolean = true, intervalMs: Long = 50): State<Long> {
    val on = enabled && LocalHudEffects.current
    val t = remember { mutableLongStateOf(0L) }
    LaunchedEffect(on, intervalMs) {
        if (!on) return@LaunchedEffect
        val start = withFrameNanos { it }
        while (true) {
            delay(intervalMs)
            // Waiting for a frame pauses the loop while the window is hidden (the frame clock is paused).
            val now = withFrameNanos { it }
            t.longValue = (now - start) / 1_000_000
        }
    }
    return t
}

/** Small uppercase HUD caption ("GEOLOCALIZZAZIONE // ITALIA"). */
@Composable
fun HudLabel(text: String, modifier: Modifier = Modifier, color: Color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines: Int = 1) {
    Text(text.uppercase(), modifier = modifier, style = MaterialTheme.typography.labelSmall.copy(letterSpacing = 1.2.sp), color = color,
        maxLines = maxLines, overflow = TextOverflow.Ellipsis)
}

/** Thin horizontal bar with a neon fill, animated between values (draw phase only). */
@Composable
fun NeonBar(fraction: Float?, color: Color, modifier: Modifier = Modifier, height: Dp = 5.dp) {
    val animated by animateFloatAsState((fraction ?: 0f).coerceIn(0f, 1f), tween(600), label = "bar")
    val track = MaterialTheme.colorScheme.surfaceVariant
    Canvas(modifier.fillMaxWidth().height(height)) {
        val r = CornerRadius(size.height / 2)
        drawRoundRect(track, cornerRadius = r)
        if (fraction == null || animated <= 0f) return@Canvas
        val w = size.width * animated
        drawRoundRect(color, Offset(0f, -size.height * 0.5f), Size(w, size.height * 2f), CornerRadius(size.height), alpha = 0.18f)
        drawRoundRect(Brush.horizontalGradient(listOf(color.copy(alpha = 0.55f), color), 0f, w), size = Size(w, size.height), cornerRadius = r)
    }
}

/**
 * A short bright segment that travels slowly around the card edge, for the few cards that deserve it (the map,
 * Spotify while playing). Drawn with a sweep gradient on the border: one stroke per tick, nothing recomposes.
 */
fun Modifier.flowingEdge(clock: State<Long>, color: Color = Tokens.cyan, radius: Dp = Tokens.radiusM, periodMs: Long = 9000): Modifier = drawWithCache {
    val stroke = Stroke(1.5.dp.toPx())
    val r = CornerRadius(radius.toPx())
    val inset = stroke.width / 2
    val c = Offset(size.width / 2, size.height / 2)
    onDrawWithContent {
        drawContent()
        val t = clock.value
        if (t == 0L) return@onDrawWithContent
        val f = (t % periodMs).toFloat() / periodMs
        val spread = 0.07f
        val stops = arrayOf(
            0f to Color.Transparent,
            (f - spread).coerceIn(0f, 1f) to Color.Transparent,
            f to color,
            (f + spread).coerceIn(0f, 1f) to Color.Transparent,
            1f to Color.Transparent,
        )
        drawRoundRect(Brush.sweepGradient(*stops, center = c), Offset(inset, inset), Size(size.width - 2 * inset, size.height - 2 * inset), r, style = stroke)
    }
}

/** False only in screenshot tests: clocks show the time once and do not schedule updates. */
val LocalLiveClocks = androidx.compose.runtime.staticCompositionLocalOf { true }

/** Current time, updated at the start of every minute. */
@Composable
fun rememberMinuteClock(): State<ZonedDateTime> {
    val now = remember { mutableStateOf(ZonedDateTime.now()) }
    val live = LocalLiveClocks.current
    LaunchedEffect(live) {
        while (live) {
            val t = ZonedDateTime.now()
            now.value = t
            delay((60 - t.second) * 1000L - t.nano / 1_000_000 + 20)
        }
    }
    return now
}

