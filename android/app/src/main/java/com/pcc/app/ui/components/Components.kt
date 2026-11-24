package com.pcc.app.ui.components

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.Tokens

@Composable
fun PccCard(modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    Card(
        modifier = modifier,
        shape = RoundedCornerShape(Tokens.radiusM),
        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceContainer),
    ) { Column(Modifier.padding(Tokens.pad), content = content) }
}

@Composable
fun SectionTitle(text: String, modifier: Modifier = Modifier, trailing: @Composable RowScope.() -> Unit = {}) {
    Row(modifier.fillMaxWidth().padding(vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(text, style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
        trailing()
    }
}

@Composable
fun StatusDot(color: Color, modifier: Modifier = Modifier) {
    Box(modifier.size(8.dp).clip(CircleShape).background(color))
}

/**
 * A metric tile. A null [value] is rendered as "n/a" with the reason — sensors are never faked.
 * [stale] greys the tile when the last sample is too old.
 */
@Composable
fun MetricTile(label: String, value: Double?, unit: String, modifier: Modifier = Modifier, reason: String? = null, max: Double? = 100.0, stale: Boolean = false, warnAt: Double? = null) {
    val progress by animateFloatAsState(((value ?: 0.0) / (max ?: 100.0)).toFloat().coerceIn(0f, 1f), label = "metric")
    val color by animateColorAsState(
        when {
            value == null || stale -> Tokens.muted
            warnAt != null && value >= warnAt -> Tokens.warn
            else -> MaterialTheme.colorScheme.primary
        }, label = "metricColor",
    )
    PccCard(modifier) {
        Text(label.uppercase(), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.height(6.dp))
        Row(verticalAlignment = Alignment.Bottom) {
            Text(value?.let { if (it >= 100 || unit == "°C") "%.0f".format(it) else "%.1f".format(it) } ?: "n/a", style = MaterialTheme.typography.headlineMedium, color = if (value == null) Tokens.muted else MaterialTheme.colorScheme.onSurface)
            if (value != null) { Spacer(Modifier.width(4.dp)); Text(unit, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(bottom = 4.dp)) }
        }
        if (value != null && max != null) {
            Spacer(Modifier.height(8.dp))
            LinearProgressIndicator(progress = { progress }, color = color, trackColor = MaterialTheme.colorScheme.surfaceVariant, modifier = Modifier.fillMaxWidth().height(4.dp).clip(CircleShape))
        }
        val note = when { stale -> "not updated"; value == null -> reason; else -> null }
        if (note != null) Text(note, style = MaterialTheme.typography.labelSmall, color = Tokens.muted, maxLines = 2, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
fun KeyValue(key: String, value: String) {
    Row(Modifier.fillMaxWidth().padding(vertical = 3.dp), horizontalArrangement = Arrangement.SpaceBetween) {
        Text(key, color = MaterialTheme.colorScheme.onSurfaceVariant, style = MaterialTheme.typography.bodyMedium)
        Text(value, style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(start = 12.dp))
    }
}

val PALETTE = listOf("#5B8DEF", "#7E57C2", "#AB47BC", "#EC407A", "#EF5350", "#FF7043", "#FFA726", "#FFCA28", "#9CCC65", "#26A69A", "#1DB954", "#29B6F6", "#5865F2", "#78909C", "#8D6E63", "#24292F")
