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
import com.pcc.app.ui.components.RingGauge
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
        ?: if (large) "Temp. non disponibile: avvia LibreHardwareMonitor sul PC" else "Temp. n/d"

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
        "cpu_temp" -> Metric("Temp. CPU", Icons.Rounded.Thermostat, Tokens.violetLight, value("cpu", "temperature"), "°C", 100.0, hw.at("cpu", "name").str(), reason("cpu", "temperature"), "cpuTemp")
        else -> Metric("Temp. GPU", Icons.Rounded.Thermostat, Tokens.violetLight, value("gpu", "temperature"), "°C", 100.0, hw.at("gpu", "name").str(), reason("gpu", "temperature"), "gpuTemp")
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
 * Hardware card in HUD style: caption and ring on top, the big figure in the metric's neon color, a bar and the
 * detail lines below, the sparkline at the bottom.
 */
@Composable
private fun MetricCard(title: String, icon: ImageVector, color: Color, value: Double?, unit: String, max: Double, detail: String?, note: String?, large: Boolean,
                       series: List<Float>?, sparkMax: Float?, model: String? = null) {
    val shown = value?.let { if (unit == "%" || unit == "°C" || it >= 100) "%.0f".format(it) else "%.1f".format(it) } ?: "n/a"
    val figure = if (value == null) Tokens.muted else readableAccent(color)
    GlassCard(Modifier.semantics(mergeDescendants = true) {}, glow = if (value != null) color else null) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(icon, null, tint = color, modifier = Modifier.size(16.dp))
            Spacer(Modifier.width(6.dp))
            Text(title.uppercase(), style = MaterialTheme.typography.titleSmall, maxLines = 1, modifier = Modifier.weight(1f))
            RingGauge(value?.let { (it / max).toFloat() }, color, size = if (large) 40.dp else 30.dp, stroke = if (large) 5.dp else 4.dp)
        }
        Spacer(Modifier.height(4.dp))
        Row(verticalAlignment = Alignment.Bottom) {
            Text(shown, style = if (large) MaterialTheme.typography.displayMedium else MaterialTheme.typography.displaySmall, color = figure, maxLines = 1)
            if (value != null) Text(unit, style = MaterialTheme.typography.titleMedium, color = figure.copy(alpha = 0.8f), modifier = Modifier.padding(start = 2.dp, bottom = 6.dp))
        }
        model?.let { Text(it, style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurface, maxLines = 1, overflow = TextOverflow.Ellipsis) }
        (note ?: detail)?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = if (large) 2 else 1, overflow = TextOverflow.Ellipsis) }
        if (value != null && unit == "%") { Spacer(Modifier.height(8.dp)); NeonBar((value / max).toFloat(), color) }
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
    GlassCard {
        CardHeader("Applicazioni attive", Icons.Rounded.Apps, Tokens.cyan) {
            IconButton(onClick = reload, modifier = Modifier.size(32.dp)) { Icon(Icons.Rounded.Refresh, "Aggiorna", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
        Spacer(Modifier.height(8.dp))
        when {
            error != null -> Text(error, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            rows == null -> repeat(limit) { SkeletonLine(Modifier.fillMaxWidth(0.8f).padding(vertical = 8.dp)) }
            rows.isEmpty() -> Text("Nessuna applicazione", color = MaterialTheme.colorScheme.onSurfaceVariant)
            else -> rows.forEach { p ->
                val name = p.at("name").str() ?: "?"
                Row(Modifier.fillMaxWidth().padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    AppIcon(name, 28.dp, avatarColors[(name.lowercase().hashCode() and 0x7fffffff) % avatarColors.size])
                    Spacer(Modifier.width(10.dp))
                    Text(name, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text("%.0f MB".format(p.at("memoryMB").num() ?: 0.0), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    Spacer(Modifier.width(10.dp))
                    Box(Modifier.size(8.dp).clip(CircleShape).background(Tokens.ok))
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
    GlassCard {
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
            Icon(q.icon, null, tint = readableAccent(q.color), modifier = Modifier.size(28.dp))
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
    GlassCard {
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

/** Compact Aurora entry: sparkle, title, live state (or a hint), chevron. Opens Aurora's screen. */
@Composable
internal fun JarvisWidget(onOpen: () -> Unit) {
    val jarvis by LocalContainer.current.jarvis.ui.collectAsStateWithLifecycle()
    val wakeOn by LocalContainer.current.jarvis.wakeWord.collectAsStateWithLifecycle()
    val onDevice by LocalContainer.current.jarvis.wakeOnDevice.collectAsStateWithLifecycle()
    // The wake phrase is heard only on the phone: without the offline Italian it's paused (Aurora's screen says why).
    val wakeWord = wakeOn && onDevice == com.pcc.app.features.jarvis.VoiceInput.OnDeviceWake.READY
    GlassCard(tint = Tokens.violet, onClick = onOpen, glow = Tokens.violet, neonBorder = true, contentPadding = androidx.compose.foundation.layout.PaddingValues(horizontal = Tokens.pad, vertical = 14.dp)) {
        Row(Modifier.semantics(mergeDescendants = true) {}, verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(40.dp).clip(CircleShape).background(Brush.linearGradient(listOf(Tokens.violet, Tokens.cyan))), contentAlignment = Alignment.Center) {
                Icon(Icons.Rounded.AutoAwesome, null, tint = Color.White, modifier = Modifier.size(22.dp))
            }
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text("Aurora", style = MaterialTheme.typography.titleSmall)
                Text(if (jarvis.phase == com.pcc.core.jarvis.JarvisPhase.STANDBY) (if (wakeWord) "Di' \"Aurora, svegliati\" o tocca per parlare" else "Tocca per parlare o scrivere") else com.pcc.app.features.jarvis.phaseLabel(jarvis.phase),
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            Box(Modifier.size(32.dp).clip(CircleShape).background(Tokens.violet.copy(alpha = 0.18f)), contentAlignment = Alignment.Center) {
                Icon(Icons.AutoMirrored.Rounded.KeyboardArrowRight, "Apri Aurora", tint = Tokens.violet)
            }
        }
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
    GlassCard {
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
                    Text("%.0f GB free of %.0f".format(free, total), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                Spacer(Modifier.height(6.dp))
                Bar(frac, if (frac >= 0.9f) Tokens.warn else Tokens.violetLight)
            }
        }
    }
}

@Composable
private fun Bar(fraction: Float, color: Color) {
    val track = MaterialTheme.colorScheme.surfaceVariant
    Canvas(Modifier.fillMaxWidth().height(6.dp)) {
        val r = androidx.compose.ui.geometry.CornerRadius(size.height / 2)
        drawRoundRect(track, cornerRadius = r)
        drawRoundRect(color, size = androidx.compose.ui.geometry.Size(size.width * fraction.coerceIn(0f, 1f), size.height), cornerRadius = r)
    }
}

@Composable
internal fun SystemWidget() {
    val c = LocalContainer.current
    val sys by c.events.system.collectAsStateWithLifecycle()
    GlassCard {
        CardHeader("Sistema", Icons.Rounded.Computer, Tokens.cyan)
        Spacer(Modifier.height(6.dp))
        KeyValue("Computer", sys.at("machineName").str() ?: "—")
        KeyValue("OS", sys.at("os").str() ?: "—")
        val up = sys.at("uptimeSeconds").num()?.toLong()
        KeyValue("Acceso da", up?.let { "%dd %02dh %02dm".format(it / 86400, it % 86400 / 3600, it % 3600 / 60) } ?: "—")
        KeyValue("Threads", sys.at("logicalProcessors").num()?.toInt()?.toString() ?: "—")
    }
}

@Composable
internal fun ProcessesWidget(limit: Int = 6) {
    val (rows, error, reload) = rememberActionData(remember(limit) { Actions.of("process.list", "Top processes", "sortBy" to "cpu", "limit" to limit) })
    GlassCard {
        CardHeader("Processi (CPU)", Icons.Rounded.Memory, Tokens.cyan) {
            IconButton(onClick = reload, modifier = Modifier.size(32.dp)) { Icon(Icons.Rounded.Refresh, "Aggiorna", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
        Spacer(Modifier.height(6.dp))
        error?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
        rows?.forEach { p -> KeyValue(p.at("name").str() ?: "?", "%.1f%% CPU · %.0f MB".format(p.at("cpuPercent").num() ?: 0.0, p.at("memoryMB").num() ?: 0.0)) }
    }
}
