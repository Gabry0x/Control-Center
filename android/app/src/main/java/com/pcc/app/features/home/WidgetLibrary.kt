package com.pcc.app.features.home

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Public
import androidx.compose.material.icons.rounded.Schedule
import androidx.compose.material.icons.rounded.Apps
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.DeveloperBoard
import androidx.compose.material.icons.rounded.Equalizer
import androidx.compose.material.icons.rounded.GraphicEq
import androidx.compose.material.icons.rounded.GridView
import androidx.compose.material.icons.rounded.Insights
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Lightbulb
import androidx.compose.material.icons.rounded.SettingsRemote
import androidx.compose.material.icons.rounded.Memory
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.PowerSettingsNew
import androidx.compose.material.icons.rounded.Remove
import androidx.compose.material.icons.rounded.SdStorage
import androidx.compose.material.icons.rounded.Speed
import androidx.compose.material.icons.rounded.Storage
import androidx.compose.material.icons.rounded.Toys
import androidx.compose.material.icons.rounded.Thermostat
import androidx.compose.material.icons.rounded.Widgets
import androidx.compose.material.icons.rounded.Wifi
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.components.IconBadge
import com.pcc.app.ui.theme.LocalPccColors
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.dashboard.GridItem
import com.pcc.core.dashboard.Span
import com.pcc.core.dashboard.WidgetCatalog
import com.pcc.core.dashboard.WidgetInfo
import com.pcc.core.dashboard.WidgetOption
import com.pcc.core.dashboard.WidgetOptions

/** Icon and accent color of each widget, for the library and the settings sheet. */
internal fun widgetIcon(id: String): Pair<ImageVector, Color> = when (id) {
    "map" -> Icons.Rounded.Public to Tokens.cyan
    "clock" -> Icons.Rounded.Schedule to Tokens.cyan
    "cpu" -> Icons.Rounded.Memory to Tokens.violet
    "ram" -> Icons.Rounded.Speed to Tokens.cyan
    "gpu" -> Icons.Rounded.DeveloperBoard to Tokens.violetLight
    "disk" -> Icons.Rounded.SdStorage to Tokens.cyanLight
    "spotify" -> Icons.Rounded.MusicNote to Tokens.ok
    "shortcuts" -> Icons.Rounded.GridView to Tokens.cyan
    "quick" -> Icons.Rounded.PowerSettingsNew to Tokens.violet
    "sonar" -> Icons.Rounded.GraphicEq to Tokens.cyan
    "network" -> Icons.Rounded.Wifi to Tokens.cyan
    "apps" -> Icons.Rounded.Apps to Tokens.cyan
    "equalizer" -> Icons.Rounded.Equalizer to Tokens.cyan
    "cpu_temp", "gpu_temp" -> Icons.Rounded.Thermostat to Tokens.violetLight
    "storage" -> Icons.Rounded.Storage to Tokens.violetLight
    "pc_temps" -> Icons.Rounded.Thermostat to Tokens.warn
    "fans" -> Icons.Rounded.Toys to Tokens.cyan
    "system" -> Icons.Rounded.Computer to Tokens.cyan
    "processes" -> Icons.Rounded.Insights to Tokens.cyan
    "smarthome" -> Icons.Rounded.Lightbulb to Tokens.cyan
    "remote" -> Icons.Rounded.SettingsRemote to Tokens.violetLight
    "jarvis" -> Icons.Rounded.AutoAwesome to Tokens.violet
    else -> Icons.Rounded.Widgets to Tokens.violet
}

/**
 * The widget library: every widget with preview, description, sizes and settings. Widgets already on the
 * dashboard are marked; the others can be added in the chosen size and land in the first free space.
 */
@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
internal fun WidgetLibrarySheet(onDashboard: Set<String>, onAdd: (String, Span) -> Unit, onDismiss: () -> Unit) {
    val chosen = remember { mutableStateMapOf<String, Span>() }
    ModalBottomSheet(onDismissRequest = onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        LazyColumn(Modifier.fillMaxWidth().navigationBarsPadding().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            item {
                Text("Aggiungi widget", style = MaterialTheme.typography.titleLarge)
                Text("Scegli una dimensione e tocca Aggiungi: il widget va nel primo spazio libero. Potrai spostarlo e ridimensionarlo.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                Spacer(Modifier.height(4.dp))
            }
            // Widgets not on the dashboard first.
            items(WidgetCatalog.all.sortedBy { it.id in onDashboard }, key = { it.id }) { info ->
                val span = chosen[info.id] ?: info.rules.default
                LibraryEntry(info, span, added = info.id in onDashboard, onSpan = { chosen[info.id] = it }, onAdd = { onAdd(info.id, span) })
            }
            item { Spacer(Modifier.height(16.dp)) }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun LibraryEntry(info: WidgetInfo, span: Span, added: Boolean, onSpan: (Span) -> Unit, onAdd: () -> Unit) {
    val colors = LocalPccColors.current
    Column(
        Modifier.fillMaxWidth().clip(RoundedCornerShape(Tokens.radiusM)).background(MaterialTheme.colorScheme.surfaceContainer)
            .border(1.dp, colors.cardBorder, RoundedCornerShape(Tokens.radiusM)).padding(14.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            WidgetPreview(info.id, span, Modifier.width(96.dp))
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f)) {
                Text(info.name, style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(info.description, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                if (info.options.isNotEmpty()) Text("Impostazioni: " + info.options.joinToString { it.label.lowercase() },
                    style = MaterialTheme.typography.labelSmall, color = Tokens.cyan, modifier = Modifier.padding(top = 4.dp))
            }
        }
        Spacer(Modifier.height(10.dp))
        Text("Dimensioni (colonne × righe)", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            info.rules.presets.forEach { p -> FilterChip(selected = p == span, onClick = { onSpan(p) }, label = { Text(p.toString()) }) }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.End) {
            if (added) OutlinedButton(onClick = {}, enabled = false) {
                Icon(Icons.Rounded.Check, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Sulla dashboard")
            } else Button(onClick = onAdd) {
                Icon(Icons.Rounded.Add, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Aggiungi")
            }
        }
    }
}

/**
 * A schematic preview of the widget at [span]: the card's proportions with a drawing of its kind of content.
 * Drawn, not the live widget, so the library opens instantly and does not start any data request.
 */
@Composable
internal fun WidgetPreview(id: String, span: Span, modifier: Modifier = Modifier) {
    val (icon, color) = widgetIcon(id)
    val track = MaterialTheme.colorScheme.surfaceVariant
    val border = LocalPccColors.current.cardBorder
    val ratio = (span.w * 1.0f) / (span.h * 0.9f)
    Box(modifier.semantics { contentDescription = "Anteprima ${WidgetCatalog[id]?.name ?: id} $span" }, contentAlignment = Alignment.Center) {
        Box(
            Modifier.fillMaxWidth(if (ratio >= 1f) 1f else ratio.coerceAtLeast(0.45f)).aspectRatio(ratio.coerceIn(0.5f, 2.6f))
                .clip(RoundedCornerShape(12.dp)).background(MaterialTheme.colorScheme.surfaceContainerHigh).border(1.dp, border, RoundedCornerShape(12.dp))
                .padding(7.dp),
        ) {
            IconBadge(icon, color, size = 18.dp)
            Canvas(Modifier.fillMaxSize().padding(top = 22.dp)) {
                val w = size.width; val h = size.height
                val sw = 3.dp.toPx()
                when (id) {
                    "cpu", "ram", "gpu", "disk", "cpu_temp", "gpu_temp" -> {
                        val r = minOf(w, h) * 0.36f
                        val c = Offset(w - r - sw, h / 2)
                        drawCircle(track, r, c, style = Stroke(sw))
                        drawArc(color, -90f, 250f, false, c - Offset(r, r), Size(r * 2, r * 2), style = Stroke(sw, cap = StrokeCap.Round))
                        drawRoundRect(color.copy(alpha = 0.8f), Offset(0f, h * 0.3f), Size(w * 0.3f, h * 0.18f), CornerRadius(4f))
                    }
                    "spotify" -> {
                        val s = minOf(h, w * 0.4f)
                        drawRoundRect(color.copy(alpha = 0.5f), Offset.Zero, Size(s, s), CornerRadius(6f))
                        drawRoundRect(track, Offset(s + 6, 4f), Size((w - s - 6) * 0.8f, 6f), CornerRadius(3f))
                        drawRoundRect(track, Offset(s + 6, 16f), Size((w - s - 6) * 0.5f, 6f), CornerRadius(3f))
                        drawRoundRect(color, Offset(s + 6, s - 8), Size((w - s - 6) * 0.6f, 4f), CornerRadius(2f))
                    }
                    "sonar", "equalizer" -> {
                        val n = if (id == "sonar") 5 else 8
                        val step = w / n
                        repeat(n) { i ->
                            val x = step * i + step / 2
                            drawLine(track, Offset(x, 0f), Offset(x, h), sw, StrokeCap.Round)
                            drawLine(color, Offset(x, h), Offset(x, h * (0.25f + 0.5f * ((i * 37) % 10) / 10f)), sw, StrokeCap.Round)
                        }
                    }
                    "map" -> {
                        // A wireframe blob with a position mark.
                        val path = androidx.compose.ui.graphics.Path().apply {
                            moveTo(w * 0.3f, h * 0.05f); lineTo(w * 0.55f, h * 0.15f); lineTo(w * 0.62f, h * 0.45f); lineTo(w * 0.8f, h * 0.7f)
                            lineTo(w * 0.7f, h * 0.95f); lineTo(w * 0.55f, h * 0.7f); lineTo(w * 0.35f, h * 0.45f); lineTo(w * 0.2f, h * 0.2f); close()
                        }
                        drawPath(path, Tokens.violet.copy(alpha = 0.35f))
                        drawPath(path, color, style = Stroke(1.5.dp.toPx()))
                        drawCircle(color, 3.dp.toPx(), Offset(w * 0.6f, h * 0.55f))
                    }
                    "clock" -> {
                        drawRoundRect(color.copy(alpha = 0.85f), Offset(w * 0.1f, h * 0.15f), Size(w * 0.8f, h * 0.35f), CornerRadius(4f))
                        drawRoundRect(track, Offset(w * 0.25f, h * 0.65f), Size(w * 0.5f, 6f), CornerRadius(3f))
                    }
                    "network" -> {
                        val path = androidx.compose.ui.graphics.Path().apply {
                            moveTo(0f, h * 0.7f); cubicTo(w * 0.25f, h * 0.2f, w * 0.45f, h * 0.9f, w * 0.65f, h * 0.4f); cubicTo(w * 0.8f, h * 0.1f, w * 0.9f, h * 0.5f, w, h * 0.3f)
                        }
                        drawPath(path, color, style = Stroke(sw, cap = StrokeCap.Round))
                    }
                    "quick", "shortcuts" -> {
                        val cols = if (span.w >= 4) 4 else 2
                        val rows = if (cols == 4) 1 else 2
                        val gap = 4.dp.toPx()
                        val tw = (w - gap * (cols - 1)) / cols
                        val th = ((h - gap * (rows - 1)) / rows).coerceAtMost(tw)
                        for (r in 0 until rows) for (c in 0 until cols) drawRoundRect(color.copy(alpha = 0.25f), Offset(c * (tw + gap), r * (th + gap)), Size(tw, th), CornerRadius(6f))
                    }
                    else -> {
                        val lines = ((h / 12.dp.toPx()).toInt()).coerceIn(1, 6)
                        repeat(lines) { i ->
                            val y = i * 12.dp.toPx()
                            drawCircle(color.copy(alpha = 0.6f), 3.dp.toPx(), Offset(3.dp.toPx(), y + 3.dp.toPx()))
                            drawRoundRect(track, Offset(10.dp.toPx(), y), Size(w * (0.55f + 0.08f * (i % 3)), 6.dp.toPx()), CornerRadius(3f))
                        }
                    }
                }
            }
        }
    }
}

/** Settings of one widget: size (presets and steppers), its own options, and removal from the dashboard. */
@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
internal fun WidgetSettingsSheet(
    item: GridItem, columns: Int, options: WidgetOptions, globalSparkline: Boolean, globalTemperature: Boolean,
    onResize: (Span) -> Unit, onOptions: (WidgetOptions) -> Unit, onRemove: () -> Unit, onDismiss: () -> Unit,
) {
    val info = WidgetCatalog[item.id] ?: return
    val rules = info.rules
    val maxW = rules.max.w.coerceAtMost(columns)
    ModalBottomSheet(onDismissRequest = onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        Column(Modifier.fillMaxWidth().navigationBarsPadding().padding(horizontal = 16.dp).padding(bottom = 16.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                val (icon, color) = widgetIcon(item.id)
                IconBadge(icon, color, size = 36.dp)
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(info.name, style = MaterialTheme.typography.titleLarge)
                    Text(info.description, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
            Spacer(Modifier.height(16.dp))
            Text("Dimensione", style = MaterialTheme.typography.titleSmall)
            Text("Da ${rules.min} a ${Span(maxW, rules.max.h)} celle. Puoi anche trascinare i bordi del widget.",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Spacer(Modifier.height(6.dp))
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                rules.presets.filter { it.w <= columns }.forEach { p ->
                    FilterChip(selected = p.w == item.w && p.h == item.h, onClick = { onResize(p) }, label = { Text(p.toString()) })
                }
            }
            Stepper("Larghezza", item.w, rules.min.w.coerceAtMost(maxW), maxW) { onResize(Span(it, item.h)) }
            Stepper("Altezza", item.h, rules.min.h, rules.max.h) { onResize(Span(item.w, it)) }

            if (info.options.isNotEmpty()) {
                HorizontalDivider(Modifier.padding(vertical = 10.dp))
                info.options.forEach { opt ->
                    val value = when (opt) {
                        WidgetOption.SPARKLINE -> options.sparkline ?: globalSparkline
                        WidgetOption.TEMPERATURE -> options.temperature ?: globalTemperature
                    }
                    OptionRow(opt.label, opt.detail, value) { on ->
                        onOptions(when (opt) {
                            WidgetOption.SPARKLINE -> options.copy(sparkline = on)
                            WidgetOption.TEMPERATURE -> options.copy(temperature = on)
                        })
                    }
                }
                if (options != WidgetOptions()) TextButton(onClick = { onOptions(WidgetOptions()) }) { Text("Usa le preferenze generali") }
            }
            HorizontalDivider(Modifier.padding(vertical = 10.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
                TextButton(onClick = onRemove) { Text("Rimuovi dalla dashboard", color = Tokens.danger) }
                FilledTonalButton(onClick = onDismiss) { Text("Fatto") }
            }
        }
    }
}

@Composable
private fun Stepper(label: String, value: Int, min: Int, max: Int, onChange: (Int) -> Unit) {
    Row(Modifier.fillMaxWidth().padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(label, style = MaterialTheme.typography.bodyLarge, modifier = Modifier.weight(1f))
        IconButton(onClick = { onChange(value - 1) }, enabled = value > min) { Icon(Icons.Rounded.Remove, "Riduci $label") }
        Text("$value", style = MaterialTheme.typography.titleMedium, modifier = Modifier.widthIn(min = 28.dp), textAlign = androidx.compose.ui.text.style.TextAlign.Center)
        IconButton(onClick = { onChange(value + 1) }, enabled = value < max) { Icon(Icons.Rounded.Add, "Aumenta $label") }
    }
}

@Composable
private fun OptionRow(title: String, detail: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth().padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.bodyLarge)
            Text(detail, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        Switch(checked = checked, onCheckedChange = onChange)
    }
}

/** Display preferences of the whole dashboard and the reset to the default layout. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun DashboardPreferencesSheet(sparklines: Boolean, temperatures: Boolean, onSparklines: (Boolean) -> Unit, onTemperatures: (Boolean) -> Unit,
                                       onReset: () -> Unit, onDismiss: () -> Unit, effects: Boolean = true, onEffects: ((Boolean) -> Unit)? = null) {
    ModalBottomSheet(onDismissRequest = onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        Column(Modifier.fillMaxWidth().navigationBarsPadding().padding(horizontal = 16.dp).padding(bottom = 16.dp)) {
            Text("Preferenze di visualizzazione", style = MaterialTheme.typography.titleLarge)
            Text("Valgono per tutti i widget che non hanno un'impostazione propria.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Spacer(Modifier.height(8.dp))
            OptionRow("Mostra grafici", "Sotto CPU, GPU, RAM e rete", sparklines, onSparklines)
            OptionRow("Mostra temperature", "Nelle card CPU e GPU", temperatures, onTemperatures)
            if (onEffects != null) OptionRow("Effetti olografici animati", "Scansione della mappa, impulso della posizione, luce sui bordi. Spenti: tutto statico, meno batteria.", effects, onEffects)
            HorizontalDivider(Modifier.padding(vertical = 10.dp))
            TextButton(onClick = onReset) { Text("Ripristina il layout predefinito") }
        }
    }
}
