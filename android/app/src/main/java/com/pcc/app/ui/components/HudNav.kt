package com.pcc.app.ui.components

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.Palette
import com.pcc.app.ui.theme.Tokens
import java.time.format.DateTimeFormatter
import java.util.Locale

/** A main section of the app (Home, Sezioni, Plugin, Impostazioni). */
data class HudTab(val route: String, val label: String, val icon: ImageVector)

/**
 * Top bar of tablets and landscape phones, in place of the side rail: app name and PC link on the left, the tabs in
 * the middle, date and connection status on the right. The date recomposes once a minute; nothing else ticks.
 */
@Composable
fun HudTopBar(
    tabs: List<HudTab>,
    selected: String?,
    onSelect: (String) -> Unit,
    pcName: String?,
    status: String,
    statusColor: Color,
    modifier: Modifier = Modifier,
) {
    Row(modifier.fillMaxWidth().height(60.dp).padding(horizontal = Tokens.pad, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        HudPanel(Modifier.weight(1f).fillMaxHeight()) {
            Column(Modifier.padding(horizontal = 12.dp), verticalArrangement = Arrangement.Center) {
                Text("PC CONTROL CENTER", style = MaterialTheme.typography.titleSmall, maxLines = 1)
                Row(verticalAlignment = Alignment.CenterVertically) {
                    StatusDot(statusColor)
                    Spacer(Modifier.width(6.dp))
                    HudLabel("Link: " + (pcName ?: "nessun PC"), color = Tokens.cyan)
                }
            }
        }
        Spacer(Modifier.width(10.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            tabs.forEach { tab -> HudTabButton(tab, tab.route == selected) { onSelect(tab.route) } }
        }
        Spacer(Modifier.width(10.dp))
        HudPanel(Modifier.weight(1f).fillMaxHeight()) {
            val now by rememberMinuteClock()
            Column(Modifier.fillMaxWidth().padding(horizontal = 12.dp), horizontalAlignment = Alignment.End, verticalArrangement = Arrangement.Center) {
                Text(now.format(DateTimeFormatter.ofPattern("EEE d MMM · HH:mm", Locale.ITALIAN)).uppercase(Locale.ITALIAN),
                    style = MaterialTheme.typography.titleSmall, maxLines = 1)
                HudLabel("Stato: $status", color = statusColor)
            }
        }
    }
}

/** Glass strip with HUD brackets, used by the top bar panels. */
@Composable
private fun HudPanel(modifier: Modifier, content: @Composable () -> Unit) {
    val shape = RoundedCornerShape(Tokens.radiusS)
    Box(
        modifier.clip(shape).background(MaterialTheme.colorScheme.surfaceContainer.copy(alpha = 0.7f))
            .border(1.dp, Brush.horizontalGradient(listOf(Tokens.violet.copy(alpha = 0.6f), Palette.Border, Tokens.cyan.copy(alpha = 0.5f))), shape)
            .hudBrackets(Tokens.cyan.copy(alpha = 0.7f), inset = 4.dp, length = 8.dp),
        contentAlignment = Alignment.CenterStart,
    ) { content() }
}

@Composable
private fun HudTabButton(tab: HudTab, selected: Boolean, onClick: () -> Unit) {
    val shape = RoundedCornerShape(Tokens.radiusS)
    val border by animateColorAsState(if (selected) Palette.VioletLight else Palette.Border, tween(200), label = "tabBorder")
    val text by animateColorAsState(if (selected) Color.White else MaterialTheme.colorScheme.onSurfaceVariant, tween(200), label = "tabText")
    Row(
        Modifier.widthIn(min = 112.dp).height(44.dp)
            .then(if (selected) Modifier.shadow(12.dp, shape, clip = false, ambientColor = Tokens.violet, spotColor = Tokens.violet) else Modifier)
            .clip(shape)
            .drawWithCache {
                val fill = if (selected) Brush.verticalGradient(listOf(Tokens.violet.copy(alpha = 0.55f), Tokens.violet.copy(alpha = 0.22f)))
                    else Brush.verticalGradient(listOf(Palette.CardAlt.copy(alpha = 0.8f), Palette.Card.copy(alpha = 0.8f)))
                val line = Brush.horizontalGradient(listOf(Color.Transparent, Tokens.cyan, Color.Transparent))
                onDrawBehind {
                    drawRect(fill)
                    if (selected) drawLine(line, Offset(size.width * 0.15f, size.height - 1.5.dp.toPx()), Offset(size.width * 0.85f, size.height - 1.5.dp.toPx()), 2.dp.toPx())
                }
            }
            .border(1.dp, border, shape)
            .clickable(role = Role.Tab, onClick = onClick)
            .semantics { this.selected = selected }
            .padding(horizontal = 16.dp),
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.Center,
    ) {
        Icon(tab.icon, null, tint = if (selected) Tokens.cyanLight else text, modifier = Modifier.size(18.dp))
        Spacer(Modifier.width(8.dp))
        Text(tab.label.uppercase(Locale.ITALIAN), style = MaterialTheme.typography.titleSmall, color = text, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}
