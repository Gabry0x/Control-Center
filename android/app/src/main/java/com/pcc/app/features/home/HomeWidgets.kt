package com.pcc.app.features.home

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.KeyboardArrowRight
import androidx.compose.material.icons.rounded.Apps
import androidx.compose.material.icons.rounded.ArrowDownward
import androidx.compose.material.icons.rounded.ArrowUpward
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Bedtime
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.DeveloperBoard
import androidx.compose.material.icons.rounded.Equalizer
import androidx.compose.material.icons.rounded.ExpandMore
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.Memory
import androidx.compose.material.icons.rounded.PowerSettingsNew
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Keyboard
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.animation.core.tween
import com.pcc.app.ui.components.AuroraMode
import com.pcc.app.ui.components.colors
import com.pcc.app.ui.components.accent
import androidx.compose.material.icons.rounded.Schedule
import androidx.compose.material.icons.rounded.RestartAlt
import androidx.compose.material.icons.rounded.SdStorage
import androidx.compose.material.icons.rounded.Speed
import androidx.compose.material.icons.rounded.Storage
import androidx.compose.material.icons.rounded.Thermostat
import androidx.compose.material.icons.rounded.Wifi
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.CardHeader
import com.pcc.app.ui.components.AppIcon
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.IconBadge
import com.pcc.app.ui.components.KeyValue
import com.pcc.app.ui.components.ArcGauge
import com.pcc.app.ui.components.TempBar
import com.pcc.app.ui.components.AuroraMiniOrb
import com.pcc.app.ui.theme.HudType
import com.pcc.app.ui.components.SkeletonLine
import com.pcc.app.ui.components.Sparkline
import com.pcc.app.ui.theme.LocalPccColors
import com.pcc.app.ui.theme.readableAccent
import com.pcc.app.ui.components.NeonBar
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.Actions
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject

// ---------------------------------------------------------------- hardware

private data class Metric(val title: String, val icon: ImageVector, val color: Color, val value: Double?, val unit: String, val max: Double,
                          val detail: String?, val reason: String?, val series: String?, val model: String? = null)

/** Hardware card: value, ring and sparkline. Collects its own flows so a sample only recomposes the cards that show it. */
@Composable
internal fun MetricWidget(id: String, large: Boolean, sparklines: Boolean, temperatures: Boolean, intervalMs: Int) {
    val c = LocalContainer.current
    val hw by c.events.hardware.collectAsStateWithLifecycle()
    val history by c.events.history.collectAsStateWithLifecycle()
    val last by c.events.lastUpdate.collectAsStateWithLifecycle()
    val colors = LocalPccColors.current
    // Stale when no sample arrived for three intervals — a timer per sample instead of a ticking clock.
    var stale by remember { mutableStateOf(false) }
    LaunchedEffect(last) { stale = false; if (last > 0) { delay(intervalMs * 3L); stale = true } }

    fun reading(vararg path: String) = hw.at(*path)
    fun value(vararg path: String) = reading(*path).at("value").num()
    fun reason(vararg path: String) = reading(*path).at("unavailable").str()
    // CPU/GPU cards: temperature on the first line (or why it is missing), the model on the second.
    fun temp(part: String) = if (!temperatures) null else value(part, "temperature")?.let { "%.0f°C".format(it) }
        ?: if (large) "Temp. n/d: ${shortSensorReason(hw) ?: "avvia LibreHardwareMonitor sul PC"}" else "Temp. n/d"
    fun tempReason(part: String) = if (value(part, "temperature") != null) null else shortSensorReason(hw) ?: reason(part, "temperature")

    val m = when (id) {
        "cpu" -> Metric("CPU", Icons.Rounded.Memory, colors.cpu, value("cpu", "usage"), "%", 100.0,
            temp("cpu"), reason("cpu", "usage"), "cpu", shortHardwareName(hw.at("cpu", "name").str()))
        "gpu" -> Metric("GPU", Icons.Rounded.DeveloperBoard, colors.gpu, value("gpu", "usage"), "%", 100.0,
            temp("gpu"), reason("gpu", "usage"), "gpu", shortHardwareName(hw.at("gpu", "name").str()))
        "ram" -> {
            val used = value("ram", "used"); val total = value("ram", "total")
            Metric("RAM", Icons.Rounded.Speed, colors.ram, value("ram", "usage"), "%", 100.0,
                if (used != null && total != null) "%.1f / %.0f GB".format(used, total) else null, reason("ram", "usage"), "ram")
        }
        "cpu_temp" -> Metric("Temp. CPU", Icons.Rounded.Thermostat, Tokens.violetLight, value("cpu", "temperature"), "°C", 100.0, hw.at("cpu", "name").str(), tempReason("cpu"), "cpuTemp")
        else -> Metric("Temp. GPU", Icons.Rounded.Thermostat, Tokens.violetLight, value("gpu", "temperature"), "°C", 100.0, hw.at("gpu", "name").str(), tempReason("gpu"), "gpuTemp")
    }
    val color = when {
        m.value == null || stale -> Tokens.muted
        m.unit == "%" && m.value >= 90 -> Tokens.warn
        m.unit == "°C" && m.value >= 85 -> Tokens.danger
        else -> m.color
    }
    MetricCard(m.title, m.icon, color, m.value, m.unit, m.max, m.detail, if (stale) "Non aggiornato" else m.reason, large,
        if (sparklines && m.series != null) history[m.series] else null, sparkMax = 100f, model = m.model)
}

/** "NVIDIA GeForce RTX 2060" → "GeForce RTX 2060", "AMD Ryzen 5 5600G with Radeon Graphics" → "Ryzen 5 5600G". */
internal fun shortHardwareName(name: String?): String? = name
    ?.replace(Regex("""\((TM|R|C)\)""", RegexOption.IGNORE_CASE), "")
    ?.replace(Regex("""\s+with\s+Radeon\s+Graphics""", RegexOption.IGNORE_CASE), "")
    ?.replace(Regex("""\s+\d+-Core\s+Processor""", RegexOption.IGNORE_CASE), "")
    ?.replace(Regex("""^(NVIDIA|AMD|Intel)\s+""", RegexOption.IGNORE_CASE), "")
    ?.replace(Regex("""\s+"""), " ")
    ?.trim()?.ifBlank { null }

/**
 * Hardware card, aura style: caption on top; the big figure in the metric's colour with model and detail; an open
 * arc gauge beside it for percentages, or a cold→hot bar for temperatures; the sparkline at the bottom.
 */
@Composable
private fun MetricCard(title: String, icon: ImageVector, color: Color, value: Double?, unit: String, max: Double, detail: String?, note: String?, large: Boolean,
                       series: List<Float>?, sparkMax: Float?, model: String? = null) {
    val shown = value?.let { if (unit == "%" || unit == "°C" || it >= 100) "%.0f".format(it) else "%.1f".format(it) } ?: "n/a"
    val figure = if (value == null) Tokens.muted else readableAccent(color)
    val temperature = unit == "°C"
    GlassCard(Modifier.semantics(mergeDescendants = true) {}, aura = if (value != null) color else Tokens.muted) {
        CardHeader(title, icon, color)
        Spacer(Modifier.height(6.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Row(verticalAlignment = Alignment.Bottom) {
                    Text(shown, style = (if (large) MaterialTheme.typography.displayMedium else MaterialTheme.typography.displaySmall).copy(fontFamily = HudType.family),
                        color = figure, maxLines = 1)
                    if (value != null) Text(unit, style = MaterialTheme.typography.titleMedium, color = figure.copy(alpha = 0.8f), modifier = Modifier.padding(start = 2.dp, bottom = 6.dp))
                }
                if (temperature) { Spacer(Modifier.height(4.dp)); TempBar(value); Spacer(Modifier.height(4.dp)) }
                model?.let { Text(it, style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurface, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                (note ?: detail)?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = if (large) 2 else 1, overflow = TextOverflow.Ellipsis) }
            }
            if (!temperature) { Spacer(Modifier.width(8.dp)); ArcGauge(value?.let { (it / max).toFloat() }, color, size = if (large) 76.dp else 64.dp) }
        }
        if (series != null && series.size >= 2) {
            Spacer(Modifier.height(8.dp))
            Sparkline(series, color, max = sparkMax)
        }
    }
}

@Composable
internal fun DiskWidget(large: Boolean) {
    val c = LocalContainer.current
    val sys by c.events.system.collectAsStateWithLifecycle()
    val disks = (sys.at("disks") as? JsonArray)?.mapNotNull { it as? JsonObject }.orEmpty()
        .filter { (it.at("totalGB").num() ?: 0.0) > 0 }
    val total = disks.sumOf { it.at("totalGB").num() ?: 0.0 }
    val used = disks.sumOf { (it.at("totalGB").num() ?: 0.0) - (it.at("freeGB").num() ?: 0.0) }
    val pct = if (total > 0) used / total * 100 else null
    val color = LocalPccColors.current.disk
    MetricCard("Disco", Icons.Rounded.SdStorage, if (pct != null && pct >= 90) Tokens.warn else color, pct, "%", 100.0,
        if (total > 0) "%.0f / %.0f GB".format(used, total) else null, if (sys == null) "In attesa del PC…" else if (disks.isEmpty()) "Nessuna unità" else null,
        large = false, series = null, sparkMax = null)
}

// ---------------------------------------------------------------- network

private fun rate(kbps: Double): String = if (kbps >= 1024) "%.1f MB/s".format(kbps / 1024) else "%.0f KB/s".format(kbps)

@Composable
internal fun NetworkWidget(large: Boolean, sparklines: Boolean) {
    val c = LocalContainer.current
    val sys by c.events.system.collectAsStateWithLifecycle()
    val history by c.events.history.collectAsStateWithLifecycle()
    val color = LocalPccColors.current.net
    val nets = (sys.at("network") as? JsonArray)?.mapNotNull { it as? JsonObject }.orEmpty()
    val down = nets.sumOf { it.at("downloadKBps").num() ?: 0.0 }
    val up = nets.sumOf { it.at("uploadKBps").num() ?: 0.0 }
    GlassCard(tint = color) {
        CardHeader("Rete", Icons.Rounded.Wifi, color) {
            nets.firstOrNull()?.at("name").str()?.let { Text(it, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(start = 8.dp)) }
        }
        Spacer(Modifier.height(12.dp))
        if (sys == null) { SkeletonLine(Modifier.fillMaxWidth(0.6f)); return@GlassCard }
        if (nets.isEmpty()) { Text("Nessuna scheda di rete attiva", color = MaterialTheme.colorScheme.onSurfaceVariant); return@GlassCard }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            Rate(Icons.Rounded.ArrowDownward, "Download", rate(down), color, Modifier.weight(1f))
            Rate(Icons.Rounded.ArrowUpward, "Upload", rate(up), Tokens.violet, Modifier.weight(1f))
        }
        val series = history["netDown"]
        if (sparklines && series.size >= 2) { Spacer(Modifier.height(10.dp)); Sparkline(series, color, max = null) }
        if (large) {
            val ips = nets.flatMap { (it.at("addresses") as? JsonArray)?.mapNotNull { a -> a.str() }.orEmpty() }.take(2)
            if (ips.isNotEmpty()) Text(ips.joinToString("  ·  "), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 8.dp))
        }
    }
}

@Composable
private fun Rate(icon: ImageVector, label: String, value: String, color: Color, modifier: Modifier) {
    Row(modifier, verticalAlignment = Alignment.CenterVertically) {
        Icon(icon, null, tint = color, modifier = Modifier.size(20.dp))
        Spacer(Modifier.width(8.dp))
        Column {
            Text(label, style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Text(value, style = MaterialTheme.typography.titleLarge, color = readableAccent(color), maxLines = 1)
        }
    }
}

// ---------------------------------------------------------------- active apps

/** Runs a read action once when connected (and on refresh); not polled, so the PC's audit log stays clean. */
@Composable
private fun rememberActionData(action: ActionDefinition): Triple<JsonArray?, String?, () -> Unit> {
    val c = LocalContainer.current
    val state by c.events.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    var rows by remember { mutableStateOf<JsonArray?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    val load: () -> Unit = {
        scope.launch {
            val r = c.engine.execute(action)
            if (r.isSuccess) { rows = r.data as? JsonArray; error = null } else error = r.message
        }
    }
    LaunchedEffect(state) { if (state == ConnectionState.CONNECTED) load() }
    return Triple(rows, error, load)
}

@Composable
internal fun ActiveAppsWidget(large: Boolean, rows: Int = if (large) 5 else 3) {
    val limit = rows
    val (rows, error, reload) = rememberActionData(remember(limit) { Actions.of("process.list", "Active apps", "sortBy" to "memory", "limit" to limit) })
    GlassCard(aura = Tokens.cyan) {
        CardHeader("Applicazioni attive", Icons.Rounded.Apps, Tokens.cyan) {
            IconButton(onClick = reload, modifier = Modifier.size(32.dp)) { Icon(Icons.Rounded.Refresh, "Aggiorna", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
        Spacer(Modifier.height(8.dp))
        when {
            error != null -> Text(error, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            rows == null -> repeat(limit) { SkeletonLine(Modifier.fillMaxWidth(0.8f).padding(vertical = 8.dp)) }
            rows.isEmpty() -> Text("Nessuna applicazione", color = MaterialTheme.colorScheme.onSurfaceVariant)
            else -> {
                val top = rows.maxOf { it.at("memoryMB").num() ?: 0.0 }.coerceAtLeast(1.0)
                rows.forEach { p ->
                    val name = p.at("name").str() ?: "?"
                    val mb = p.at("memoryMB").num() ?: 0.0
                    val color = avatarColors[(name.lowercase().hashCode() and 0x7fffffff) % avatarColors.size]
                    Row(Modifier.fillMaxWidth().padding(vertical = 5.dp), verticalAlignment = Alignment.CenterVertically) {
                        AppIcon(name, 28.dp, color)
                        Spacer(Modifier.width(10.dp))
                        Column(Modifier.weight(1f)) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Text(name, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Text(if (mb >= 1024) "%.1f GB".format(mb / 1024) else "%.0f MB".format(mb), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            Spacer(Modifier.height(4.dp))
                            Bar((mb / top).toFloat(), color, height = 3)
                        }
                    }
                }
            }
        }
    }
}

private val avatarColors = listOf(Tokens.violet, Tokens.cyan, Tokens.cyan, Tokens.cyanLight, Tokens.violetLight, Tokens.violetLight)

@Composable
private fun AppAvatar(name: String) {
    val color = avatarColors[(name.lowercase().hashCode() and 0x7fffffff) % avatarColors.size]
    Box(Modifier.size(28.dp).clip(RoundedCornerShape(9.dp)).background(color.copy(alpha = 0.18f)), contentAlignment = Alignment.Center) {
        Text(name.take(1).uppercase(), style = MaterialTheme.typography.labelLarge, color = color)
    }
}

// ---------------------------------------------------------------- quick controls

private data class Quick(val label: String, val icon: ImageVector, val color: Color, val action: ActionDefinition)

private val quickActions = listOf(
    Quick("Blocca", Icons.Rounded.Lock, Tokens.cyan, Actions.of("system.lock", "Lock PC")),
    Quick("Sospendi", Icons.Rounded.Bedtime, Tokens.violet, Actions.of("system.sleep", "Sleep")),
    Quick("Riavvia", Icons.Rounded.RestartAlt, Tokens.violetLight, Actions.of("system.restart", "Restart PC")),
    Quick("Spegni", Icons.Rounded.PowerSettingsNew, Tokens.danger, Actions.of("system.shutdown", "Shut down PC")),
)

/** Power controls. Restart, sleep and shutdown are critical actions: the engine asks for confirmation first. */
@Composable
internal fun QuickControlsWidget(large: Boolean) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    GlassCard(aura = Tokens.violetLight) {
        CardHeader("Controlli rapidi", Icons.Rounded.PowerSettingsNew, Tokens.violet)
        Spacer(Modifier.height(12.dp))
        val rows = if (large) listOf(quickActions) else quickActions.chunked(2)
        Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
            rows.forEach { row ->
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    row.forEach { q ->
                        QuickTile(q, Modifier.weight(1f)) {
                            scope.launch { val r = c.engine.execute(q.action); snackbar.showSnackbar(r.message.ifBlank { q.label }) }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun QuickTile(q: Quick, modifier: Modifier, onClick: () -> Unit) {
    GlassCard(modifier, onClick = onClick, accent = q.color, glow = if (q.color == Tokens.danger) q.color else null,
        contentPadding = androidx.compose.foundation.layout.PaddingValues(vertical = 12.dp, horizontal = 6.dp)) {
        Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
            Box(Modifier.size(38.dp).clip(CircleShape).background(q.color.copy(alpha = 0.15f)), contentAlignment = Alignment.Center) {
                Icon(q.icon, null, tint = readableAccent(q.color), modifier = Modifier.size(22.dp))
            }
            Spacer(Modifier.height(6.dp))
            Text(q.label, style = MaterialTheme.typography.labelLarge, color = if (q.color == Tokens.danger) Tokens.danger else MaterialTheme.colorScheme.onSurface,
                maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

// ---------------------------------------------------------------- equalizer

private class EqState(val available: Boolean, val reason: String?, val active: List<Double>?, val presets: Map<String, List<Double>>)

private fun JsonArray.doubles() = mapNotNull { it.num() }

/** System equalizer (Equalizer APO on the PC): on/off, preset, and a picture of the 10 bands. */
@Composable
internal fun EqualizerWidget(large: Boolean) {
    val c = LocalContainer.current
    val connection by c.events.state.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var eq by remember { mutableStateOf<EqState?>(null) }
    var menu by remember { mutableStateOf(false) }

    fun parse(data: Any?, message: String): EqState {
        val o = data as? JsonObject
        val presets = (o?.get("presets") as? JsonObject)?.mapValues { (_, v) -> (v as? JsonArray)?.doubles().orEmpty() }.orEmpty()
        return EqState(o.at("available").str() == "true", o.at("reason").str() ?: message.ifBlank { null }, (o?.get("active") as? JsonArray)?.doubles(), presets)
    }
    fun load() = scope.launch { val r = c.engine.execute(Actions.of("equalizer.status", "Equalizer status")); eq = parse(r.data, r.message) }
    fun applyEq(action: ActionDefinition, gainsFromResult: Boolean) = scope.launch {
        val r = c.engine.execute(action)
        if (!r.isSuccess) { snackbar.showSnackbar(r.message); return@launch }
        val current = eq ?: return@launch
        eq = EqState(current.available, current.reason, if (gainsFromResult) (r.data as? JsonArray)?.doubles() else null, current.presets)
    }
    LaunchedEffect(connection) { if (connection == ConnectionState.CONNECTED) load() }

    val state = eq
    val activePreset = state?.active?.let { a -> state.presets.entries.firstOrNull { it.value == a }?.key ?: "Personalizzato" }
    GlassCard(aura = Tokens.cyan) {
        CardHeader("Equalizzatore (APO)", Icons.Rounded.Equalizer, Tokens.cyan) {
            if (state?.available == true) Switch(checked = state.active != null, onCheckedChange = { on ->
                if (on) applyEq(Actions.of("equalizer.apply_preset", "Equalizer on", "preset" to "Flat"), true)
                else applyEq(Actions.of("equalizer.disable", "Equalizer off"), false)
            })
        }
        Spacer(Modifier.height(10.dp))
        when {
            state == null -> SkeletonLine(Modifier.fillMaxWidth(0.7f))
            !state.available -> Text(state.reason ?: "Installa Equalizer APO sul PC per usare questo equalizzatore, oppure usa il widget Sonar.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            else -> {
                EqBands(state.active ?: List(10) { 0.0 }, enabled = state.active != null, height = if (large) 96 else 72)
                Spacer(Modifier.height(10.dp))
                Box {
                    OutlinedButton(onClick = { menu = true }) {
                        Text("Preset: " + (activePreset ?: "Spento"), maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Icon(Icons.Rounded.ExpandMore, null)
                    }
                    DropdownMenu(expanded = menu, onDismissRequest = { menu = false }) {
                        state.presets.keys.forEach { name ->
                            DropdownMenuItem(text = { Text(name) }, onClick = { menu = false; applyEq(Actions.of("equalizer.apply_preset", "EQ $name", "preset" to name), true) })
                        }
                    }
                }
            }
        }
    }
}

/** Ten vertical sliders drawn as lines with a knob at each band's gain (−12…+12 dB). Display only. */
@Composable
private fun EqBands(gains: List<Double>, enabled: Boolean, height: Int) {
    val track = MaterialTheme.colorScheme.surfaceVariant
    val color = if (enabled) Tokens.cyan else Tokens.muted
    Canvas(Modifier.fillMaxWidth().height(height.dp).semantics { contentDescription = "Equalizer bands: " + gains.joinToString { "%.0f".format(it) } + " dB" }) {
        val n = gains.size.coerceAtLeast(1)
        val step = size.width / n
        val stroke = 4.dp.toPx()
        gains.forEachIndexed { i, g ->
            val x = step * i + step / 2
            drawLine(track, Offset(x, 0f), Offset(x, size.height), stroke, StrokeCap.Round)
            val y = size.height / 2 - (g / 12.0).toFloat().coerceIn(-1f, 1f) * (size.height / 2 - stroke)
            drawLine(Brush.verticalGradient(listOf(color, color.copy(alpha = 0.4f))), Offset(x, size.height), Offset(x, y), stroke, StrokeCap.Round)
            drawCircle(Color.White, stroke * 1.2f, Offset(x, y))
            drawCircle(color, stroke * 0.7f, Offset(x, y))
        }
    }
}

// ---------------------------------------------------------------- Aurora (JARVIS)

/**
 * Aurora on the Home: her small aura (same colours as her screen, per state), her state and a live line (what she
 * hears, what she is doing, her answer) and a microphone that talks to her without opening her screen. At two rows
 * or more it also shows the last exchange, a few ready requests and a button to write. Tapping the card opens Aurora.
 */
@Composable
internal fun JarvisWidget(onOpen: () -> Unit, tall: Boolean = false) {
    val c = LocalContainer.current
    val jarvis by c.jarvis.ui.collectAsStateWithLifecycle()
    val wakeOn by c.jarvis.wakeWord.collectAsStateWithLifecycle()
    val onDevice by c.jarvis.wakeOnDevice.collectAsStateWithLifecycle()
    val ears by c.jarvis.ears.collectAsStateWithLifecycle()
    val heard by c.jarvis.heard.collectAsStateWithLifecycle()
    val sending by c.jarvis.asking.collectAsStateWithLifecycle()
    val speaking by c.jarvis.voice.speaking.collectAsStateWithLifecycle()
    // The wake phrase is heard only on the phone: without the offline Italian it's paused (Aurora's screen says why).
    val wakeWord = wakeOn && onDevice == com.pcc.app.features.jarvis.VoiceInput.OnDeviceWake.READY
    val listening = ears == com.pcc.app.features.jarvis.JarvisController.Ears.REQUEST
    val phase = jarvis.phase
    val mode = when {
        phase == com.pcc.core.jarvis.JarvisPhase.ERROR && !listening && !speaking -> AuroraMode.ERROR
        listening -> AuroraMode.LISTENING
        speaking -> AuroraMode.SPEAKING
        sending || phase == com.pcc.core.jarvis.JarvisPhase.THINKING || phase == com.pcc.core.jarvis.JarvisPhase.EXECUTING -> AuroraMode.THINKING
        else -> AuroraMode.STANDBY
    }
    val target = mode.colors()
    val main by androidx.compose.animation.animateColorAsState(target.main, tween(500), label = "auroraMain")
    val light by androidx.compose.animation.animateColorAsState(target.light, tween(500), label = "auroraLight")
    val third by androidx.compose.animation.animateColorAsState(target.third, tween(500), label = "auroraThird")
    val accent = mode.accent()
    val pill = when (mode) {
        AuroraMode.LISTENING -> "Ti ascolto"
        AuroraMode.THINKING -> "Sto elaborando"
        AuroraMode.SPEAKING -> "Sto parlando"
        AuroraMode.ERROR -> "Problema"
        else -> "Pronta"
    }
    val line = when (mode) {
        AuroraMode.LISTENING -> heard?.takeIf { it.isNotBlank() }?.let { "«$it…»" } ?: "Ti ascolto…"
        AuroraMode.THINKING -> jarvis.detail?.takeIf { it.isNotBlank() } ?: "Sto elaborando…"
        AuroraMode.SPEAKING -> jarvis.lastAssistant?.text ?: "Sto parlando…"
        AuroraMode.ERROR -> jarvis.error ?: jarvis.detail ?: "Qualcosa non va: tocca per i dettagli"
        else -> if (wakeWord) "Di' \"Aurora, svegliati\" o tocca il microfono" else "Tocca il microfono o scrivi"
    }
    val spinMs = when (mode) { AuroraMode.LISTENING -> 4000; AuroraMode.THINKING -> 1600; AuroraMode.SPEAKING -> 3000; AuroraMode.ERROR -> 12000; else -> 9000 }
    val breathe = mode == AuroraMode.LISTENING || mode == AuroraMode.THINKING || mode == AuroraMode.SPEAKING
    // The mic talks to Aurora right here; without the permission (or a recognizer) her screen asks for it.
    val mic: () -> Unit = {
        when {
            listening -> c.jarvis.stopListening()
            c.jarvis.canListen() -> c.jarvis.listenNow()
            else -> onOpen()
        }
    }
    val pad = if (tall) androidx.compose.foundation.layout.PaddingValues(14.dp) else androidx.compose.foundation.layout.PaddingValues(horizontal = 12.dp, vertical = 8.dp)
    GlassCard(aura = main, onClick = onOpen, glow = main.copy(alpha = 0.7f), contentPadding = pad) {
        if (!tall) {
            Row(Modifier.fillMaxWidth().weight(1f), verticalAlignment = Alignment.CenterVertically) {
                AuroraMiniOrb(main, light, third, size = 52.dp, spinMs = spinMs, breathe = breathe)
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f).semantics(mergeDescendants = true) {}) {
                    AuroraTitle(pill, accent, main)
                    Spacer(Modifier.height(3.dp))
                    Text(line, style = MaterialTheme.typography.bodySmall, color = if (mode == AuroraMode.THINKING) accent else MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                Spacer(Modifier.width(8.dp))
                AuroraMicButton(listening, main, light, mic)
            }
        } else {
            Row(Modifier.fillMaxWidth().weight(1f), verticalAlignment = Alignment.CenterVertically) {
                AuroraMiniOrb(main, light, third, size = 72.dp, spinMs = spinMs, breathe = breathe)
                Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f).semantics(mergeDescendants = true) {}) {
                    AuroraTitle(pill, accent, main)
                    Spacer(Modifier.height(6.dp))
                    val you = if (listening) null else jarvis.lastUser?.text
                    you?.let { Text("Tu · $it", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                    val reply = if (mode == AuroraMode.STANDBY) jarvis.lastAssistant?.text ?: line else line
                    Text(reply, style = MaterialTheme.typography.bodyMedium, color = if (mode == AuroraMode.THINKING) accent else MaterialTheme.colorScheme.onSurface,
                        maxLines = 2, overflow = TextOverflow.Ellipsis)
                }
            }
            Spacer(Modifier.height(10.dp))
            androidx.compose.foundation.layout.BoxWithConstraints(Modifier.fillMaxWidth()) {
                // As many ready requests as fit beside the two buttons.
                val room = ((maxWidth - 104.dp) / 116.dp).toInt().coerceIn(0, auroraSuggestions.size)
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    auroraSuggestions.take(room).forEach { (label, request) ->
                        androidx.compose.material3.OutlinedButton(onClick = { c.jarvis.submit(request) }, enabled = !sending,
                            shape = CircleShape, border = androidx.compose.foundation.BorderStroke(1.dp, light.copy(alpha = 0.3f)),
                            contentPadding = androidx.compose.foundation.layout.PaddingValues(horizontal = 12.dp),
                            modifier = Modifier.height(44.dp)) { Text(label, style = MaterialTheme.typography.labelLarge, maxLines = 1) }
                    }
                    Spacer(Modifier.weight(1f))
                    IconButton(onClick = onOpen, modifier = Modifier.size(44.dp).clip(CircleShape).background(MaterialTheme.colorScheme.onSurface.copy(alpha = 0.06f))) {
                        Icon(Icons.Rounded.Keyboard, "Scrivi ad Aurora", Modifier.size(20.dp))
                    }
                    AuroraMicButton(listening, main, light, mic)
                }
            }
        }
    }
}

/** Ready requests on the two-row Aurora widget: label on the chip, what is sent to her. */
private val auroraSuggestions = listOf(
    "Buongiorno" to "Aurora buongiorno",
    "Che abbiamo oggi?" to "Che abbiamo oggi?",
    "Che tempo fa?" to "Che tempo fa?",
    "Metti musica" to "Metti un po' di musica",
)

@Composable
private fun AuroraTitle(pill: String, accent: Color, main: Color) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Text("Aurora", style = MaterialTheme.typography.titleSmall.copy(fontFamily = HudType.family))
        Spacer(Modifier.width(8.dp))
        Row(Modifier.clip(CircleShape).background(main.copy(alpha = 0.16f)).padding(horizontal = 8.dp, vertical = 2.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(6.dp).clip(CircleShape).background(accent))
            Spacer(Modifier.width(5.dp))
            Text(pill, style = MaterialTheme.typography.labelSmall, color = accent, maxLines = 1)
        }
    }
}

/** Gradient microphone; while Aurora listens it becomes a stop button. */
@Composable
private fun AuroraMicButton(listening: Boolean, main: Color, light: Color, onClick: () -> Unit) {
    Box(Modifier.size(44.dp).clip(CircleShape).background(Brush.linearGradient(listOf(main, light)))
        .clickable(role = androidx.compose.ui.semantics.Role.Button, onClickLabel = if (listening) "Smetti di ascoltare" else "Parla con Aurora", onClick = onClick)
        .semantics { contentDescription = if (listening) "Smetti di ascoltare" else "Parla con Aurora" },
        contentAlignment = Alignment.Center) {
        Icon(if (listening) Icons.Rounded.Stop else Icons.Rounded.Mic, null, tint = Color(0xFF04050A), modifier = Modifier.size(22.dp))
    }
}

private fun Modifier.clickableButton(onClick: () -> Unit) = this.then(
    Modifier.clickable(role = androidx.compose.ui.semantics.Role.Button, onClick = onClick),
)

// ---------------------------------------------------------------- classic widgets (restyled)

@Composable
internal fun StorageWidget() {
    val c = LocalContainer.current
    val sys by c.events.system.collectAsStateWithLifecycle()
    GlassCard(aura = Tokens.violetLight) {
        CardHeader("Archiviazione", Icons.Rounded.Storage, Tokens.violetLight)
        Spacer(Modifier.height(8.dp))
        val disks = (sys.at("disks") as? JsonArray)?.mapNotNull { it as? JsonObject }.orEmpty()
        if (disks.isEmpty()) Text(if (sys == null) "In attesa del PC…" else "Nessuna unità", color = MaterialTheme.colorScheme.onSurfaceVariant)
        disks.forEach { d ->
            val total = d.at("totalGB").num() ?: 0.0; val free = d.at("freeGB").num() ?: 0.0
            val frac = if (total > 0) ((total - free) / total).toFloat() else 0f
            Column(Modifier.padding(vertical = 6.dp)) {
                Row {
                    Text("${d.at("name").str().orEmpty()} ${d.at("label").str().orEmpty()}", style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text("%.0f GB liberi di %.0f".format(free, total), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                Spacer(Modifier.height(6.dp))
                Bar(frac, if (frac >= 0.9f) Tokens.warn else Tokens.violetLight, glow = true)
            }
        }
    }
}

@Composable
private fun Bar(fraction: Float, color: Color, height: Int = 6, glow: Boolean = false) {
    val track = MaterialTheme.colorScheme.onSurface.copy(alpha = 0.07f)
    Canvas(Modifier.fillMaxWidth().height(height.dp)) {
        val r = androidx.compose.ui.geometry.CornerRadius(size.height / 2)
        val w = size.width * fraction.coerceIn(0f, 1f)
        drawRoundRect(track, cornerRadius = r)
        if (glow && w > 0f) drawRoundRect(color.copy(alpha = 0.25f), topLeft = Offset(0f, -size.height * 0.5f), size = androidx.compose.ui.geometry.Size(w, size.height * 2f), cornerRadius = r)
        drawRoundRect(Brush.horizontalGradient(listOf(color.copy(alpha = 0.65f), color), endX = w.coerceAtLeast(1f)), size = androidx.compose.ui.geometry.Size(w, size.height), cornerRadius = r)
    }
}

@Composable
internal fun SystemWidget() {
    val c = LocalContainer.current
    val sys by c.events.system.collectAsStateWithLifecycle()
    GlassCard(aura = Tokens.cyan) {
        CardHeader("Info sistema", Icons.Rounded.Computer, Tokens.cyan)
        Spacer(Modifier.height(10.dp))
        val up = sys.at("uptimeSeconds").num()?.toLong()
        val facts = listOf(
            Triple(Icons.Rounded.Computer, "Computer", sys.at("machineName").str() ?: "—"),
            Triple(Icons.Rounded.DeveloperBoard, "Sistema", sys.at("os").str() ?: "—"),
            Triple(Icons.Rounded.Schedule, "Acceso da", up?.let { "%dg %02dh %02dm".format(it / 86400, it % 86400 / 3600, it % 3600 / 60) } ?: "—"),
            Triple(Icons.Rounded.Memory, "Thread", sys.at("logicalProcessors").num()?.toInt()?.toString() ?: "—"),
        )
        Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
            facts.chunked(2).forEach { pair ->
                Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    pair.forEach { (icon, label, value) ->
                        Row(Modifier.weight(1f), verticalAlignment = Alignment.CenterVertically) {
                            Icon(icon, null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(16.dp))
                            Spacer(Modifier.width(8.dp))
                            Column {
                                Text(label.uppercase(), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
                                Text(value, style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
internal fun ProcessesWidget(limit: Int = 6) {
    val (rows, error, reload) = rememberActionData(remember(limit) { Actions.of("process.list", "Top processes", "sortBy" to "cpu", "limit" to limit) })
    GlassCard(aura = Tokens.cyan) {
        CardHeader("Processi (CPU)", Icons.Rounded.Memory, Tokens.cyan) {
            IconButton(onClick = reload, modifier = Modifier.size(32.dp)) { Icon(Icons.Rounded.Refresh, "Aggiorna", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
        Spacer(Modifier.height(6.dp))
        error?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
        rows?.forEach { p ->
            val cpu = p.at("cpuPercent").num() ?: 0.0
            Row(Modifier.fillMaxWidth().padding(vertical = 5.dp), verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text(p.at("name").str() ?: "?", style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Spacer(Modifier.height(4.dp))
                    Bar((cpu / 100.0 * 6).toFloat(), Tokens.cyan, height = 3)
                }
                Text("%.1f%%".format(cpu), style = MaterialTheme.typography.labelLarge.copy(fontFamily = HudType.family), color = Tokens.cyanLight,
                    modifier = Modifier.padding(start = 10.dp).width(52.dp), textAlign = androidx.compose.ui.text.style.TextAlign.End, maxLines = 1)
                Text("%.0f MB".format(p.at("memoryMB").num() ?: 0.0), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.width(64.dp), textAlign = androidx.compose.ui.text.style.TextAlign.End, maxLines = 1)
            }
        }
    }
}
