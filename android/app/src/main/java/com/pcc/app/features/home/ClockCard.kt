package com.pcc.app.features.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.rememberHudClock
import com.pcc.app.ui.components.rememberMinuteClock
import com.pcc.app.ui.theme.Tokens
import java.time.format.DateTimeFormatter
import java.util.Locale

/**
 * Clock widget: big time, date in Italian and the place from the map. Recomposes once a minute; on roomy sizes a
 * radar dial turns slowly next to it (draw phase only, stopped when animations are off).
 */
@Composable
fun ClockCard(place: String?, modifier: Modifier = Modifier) {
    val now by rememberMinuteClock()
    val date = now.format(DateTimeFormatter.ofPattern("EEEE d MMM", Locale.ITALIAN)).replaceFirstChar { it.titlecase(Locale.ITALIAN) }
    GlassCard(modifier, aura = Tokens.cyan) {
        BoxWithConstraints(Modifier.fillMaxWidth().weight(1f)) {
            val big = maxHeight >= 150.dp && maxWidth >= 200.dp
            val timeSize = (minOf(maxWidth.value / 3.4f, maxHeight.value / (if (big) 3.2f else 2.0f))).coerceIn(30f, 84f).sp
            Column(Modifier.fillMaxSize(), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
                Text(now.format(DateTimeFormatter.ofPattern("HH:mm")), style = MaterialTheme.typography.displayLarge.copy(fontSize = timeSize, lineHeight = timeSize),
                    color = Tokens.cyan, maxLines = 1)
                Text(date, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                if (big) {
                    Spacer(Modifier.height(10.dp))
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Radar(Modifier.height(56.dp).aspectRatio(1f))
                        Spacer(Modifier.width(12.dp))
                        Column {
                            HudLabel("Posizione")
                            Text(place ?: "—", style = MaterialTheme.typography.titleSmall, maxLines = 2, overflow = TextOverflow.Ellipsis)
                        }
                    }
                } else if (place != null) {
                    Spacer(Modifier.height(4.dp))
                    HudLabel(place, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
    }
}

/** Small radar dial with a slow sweep. */
@Composable
private fun Radar(modifier: Modifier) {
    val clock = rememberHudClock(intervalMs = 66)
    Box(modifier.drawWithCache {
        val c = Offset(size.width / 2, size.height / 2)
        val r = size.minDimension / 2 - 1.dp.toPx()
        val hair = Stroke(1.dp.toPx())
        val sweep = Brush.sweepGradient(0f to Color.Transparent, 0.86f to Color.Transparent, 1f to Tokens.cyan.copy(alpha = 0.5f), center = c)
        onDrawBehind {
            for (k in 1..3) drawCircle(Tokens.cyan.copy(alpha = 0.18f + 0.1f * k), r * k / 3, c, style = hair)
            drawLine(Tokens.cyan.copy(alpha = 0.2f), c - Offset(r, 0f), c + Offset(r, 0f), 1f)
            drawLine(Tokens.cyan.copy(alpha = 0.2f), c - Offset(0f, r), c + Offset(0f, r), 1f)
            val angle = (clock.value % 5000) / 5000f * 360f
            rotate(angle, c) { drawArc(sweep, -50f, 50f, true, c - Offset(r, r), Size(r * 2, r * 2)) }
            drawCircle(Tokens.cyan, 2.dp.toPx(), c)
        }
    })
}
