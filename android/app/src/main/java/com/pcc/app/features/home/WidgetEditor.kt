package com.pcc.app.features.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.KeyboardArrowDown
import androidx.compose.material.icons.rounded.KeyboardArrowUp
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.data.AppSettings
import com.pcc.app.data.WidgetSize
import kotlinx.coroutines.launch

internal val widgetLabels = mapOf(
    "spotify" to "Spotify", "cpu" to "CPU", "gpu" to "GPU", "ram" to "RAM", "disk" to "Disk", "quick" to "Quick controls",
    "apps" to "Active apps", "network" to "Network", "equalizer" to "Equalizer", "ai" to "AI assistant",
    "cpu_temp" to "CPU temperature", "gpu_temp" to "GPU temperature", "storage" to "Storage (per drive)", "system" to "System info",
    "processes" to "Top processes",
)

/** Dashboard customization. Every change is saved immediately (settings.json), so it survives restarts. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun WidgetEditor(onDone: () -> Unit) {
    val c = LocalContainer.current
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    fun update(transform: (AppSettings) -> AppSettings) { scope.launch { c.settings.update(transform) } }
    val shown = settings.homeWidgets
    val hidden = AppSettings.ALL_WIDGETS.filterNot { it in shown }

    ModalBottomSheet(onDismissRequest = onDone, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        LazyColumn(Modifier.fillMaxWidth().navigationBarsPadding().padding(horizontal = 16.dp)) {
            item {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("Customize dashboard", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
                    TextButton(onClick = onDone) { Text("Done") }
                }
                Text("Show, hide, reorder and resize the cards. Changes are saved automatically.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                Spacer(Modifier.height(12.dp))
            }
            items(shown, key = { "on-$it" }) { w ->
                val i = shown.indexOf(w)
                EditorRow(w, visible = true, size = settings.sizeOf(w),
                    onVisible = { update { s -> s.copy(homeWidgets = s.homeWidgets - w) } },
                    onSize = { size -> update { s -> s.copy(widgetSizes = s.widgetSizes + (w to size)) } },
                    onUp = if (i > 0) ({ update { s -> s.copy(homeWidgets = s.homeWidgets.move(w, -1)) } }) else null,
                    onDown = if (i < shown.size - 1) ({ update { s -> s.copy(homeWidgets = s.homeWidgets.move(w, +1)) } }) else null)
            }
            if (hidden.isNotEmpty()) item {
                HorizontalDivider(Modifier.padding(vertical = 8.dp))
                Text("Hidden", style = MaterialTheme.typography.labelLarge, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            items(hidden, key = { "off-$it" }) { w ->
                EditorRow(w, visible = false, size = settings.sizeOf(w),
                    onVisible = { update { s -> s.copy(homeWidgets = s.homeWidgets + w) } }, onSize = null, onUp = null, onDown = null)
            }
            item {
                HorizontalDivider(Modifier.padding(vertical = 8.dp))
                ToggleRow("Show graphs", "Sparklines under CPU, GPU, RAM and network", settings.showSparklines) { on -> update { it.copy(showSparklines = on) } }
                ToggleRow("Show temperatures", "On the CPU and GPU cards", settings.showTemperatures) { on -> update { it.copy(showTemperatures = on) } }
                Spacer(Modifier.height(8.dp))
                TextButton(onClick = {
                    update { it.copy(homeWidgets = AppSettings.DEFAULT_WIDGETS, widgetSizes = emptyMap(), showSparklines = true, showTemperatures = true) }
                }) { Text("Reset to default layout") }
                Spacer(Modifier.height(16.dp))
            }
        }
    }
}

private fun List<String>.move(item: String, by: Int): List<String> {
    val from = indexOf(item); val to = from + by
    if (from < 0 || to !in indices) return this
    return toMutableList().apply { add(to, removeAt(from)) }
}

@Composable
private fun EditorRow(id: String, visible: Boolean, size: WidgetSize, onVisible: () -> Unit, onSize: ((WidgetSize) -> Unit)?, onUp: (() -> Unit)?, onDown: (() -> Unit)?) {
    Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Switch(checked = visible, onCheckedChange = { onVisible() })
        Spacer(Modifier.width(12.dp))
        Text(widgetLabels[id] ?: id, style = MaterialTheme.typography.bodyLarge, modifier = Modifier.weight(1f))
        if (onSize != null && id !in AppSettings.FIXED_SIZE) {
            Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
                FilterChip(size == WidgetSize.SMALL, { onSize(WidgetSize.SMALL) }, { Text("S") })
                FilterChip(size == WidgetSize.LARGE, { onSize(WidgetSize.LARGE) }, { Text("L") })
            }
        }
        if (visible) {
            IconButton(onClick = { onUp?.invoke() }, enabled = onUp != null, modifier = Modifier.size(40.dp)) { Icon(Icons.Rounded.KeyboardArrowUp, "Move ${widgetLabels[id] ?: id} up") }
            IconButton(onClick = { onDown?.invoke() }, enabled = onDown != null, modifier = Modifier.size(40.dp)) { Icon(Icons.Rounded.KeyboardArrowDown, "Move ${widgetLabels[id] ?: id} down") }
        }
    }
}

@Composable
private fun ToggleRow(title: String, detail: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        androidx.compose.foundation.layout.Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.bodyLarge)
            Text(detail, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        Switch(checked = checked, onCheckedChange = onChange)
    }
}
