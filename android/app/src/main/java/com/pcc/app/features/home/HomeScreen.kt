package com.pcc.app.features.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDownward
import androidx.compose.material.icons.filled.ArrowUpward
import androidx.compose.material.icons.filled.AutoAwesome
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.ExtendedFloatingActionButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.data.AppSettings
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.KeyValue
import com.pcc.app.ui.components.MetricTile
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.components.StatusDot
import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull

internal fun JsonElement?.at(vararg path: String): JsonElement? = path.fold(this) { e, k -> (e as? JsonObject)?.get(k) }
internal fun JsonElement?.num(): Double? = (this as? JsonPrimitive)?.takeIf { !it.isString }?.doubleOrNull
internal fun JsonElement?.str(): String? = (this as? JsonPrimitive)?.contentOrNull

private data class Reading(val value: Double?, val unit: String, val reason: String?)
private fun JsonObject?.reading(vararg path: String): Reading {
    val r = this.at(*path)
    return Reading(r.at("value").num(), r.at("unit").str() ?: "", r.at("unavailable").str())
}

private val labels = mapOf("cpu" to "CPU usage", "gpu" to "GPU usage", "ram" to "RAM", "cpu_temp" to "CPU temp", "gpu_temp" to "GPU temp",
    "network" to "Network", "storage" to "Storage", "system" to "System", "processes" to "Top processes")

@Composable
fun HomeScreen(onOpenAi: () -> Unit, onPair: () -> Unit) {
    val c = LocalContainer.current
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val state by c.events.state.collectAsStateWithLifecycle()
    val hw by c.events.hardware.collectAsStateWithLifecycle()
    val sys by c.events.system.collectAsStateWithLifecycle()
    val last by c.events.lastUpdate.collectAsStateWithLifecycle()
    var now by remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(Unit) { while (true) { delay(1000); now = System.currentTimeMillis() } }
    val stale = last > 0 && now - last > settings.hardwareIntervalMs * 3L
    var editing by remember { mutableStateOf(false) }
    val pc = settings.activePc

    Box(Modifier.fillMaxSize()) {
        LazyVerticalGrid(GridCells.Fixed(2), Modifier.fillMaxSize().padding(horizontal = Tokens.pad),
            horizontalArrangement = Arrangement.spacedBy(Tokens.gap), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
            item(span = { GridItemSpan(2) }) {
                Row(Modifier.padding(top = 20.dp, bottom = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text(pc?.name ?: "No PC paired", style = MaterialTheme.typography.headlineMedium)
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            StatusDot(when (state) { ConnectionState.CONNECTED -> Tokens.ok; ConnectionState.CONNECTING -> Tokens.warn; else -> Tokens.danger })
                            Spacer(Modifier.width(6.dp))
                            Text(when (state) {
                                ConnectionState.CONNECTED -> "Connected"; ConnectionState.CONNECTING -> "Connecting…"
                                ConnectionState.UNAUTHORIZED -> "Access revoked — pair again"; ConnectionState.ERROR -> "Offline (${c.events.lastError ?: "unreachable"})"
                                ConnectionState.DISCONNECTED -> "Disconnected"
                            }, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                    IconButton(onClick = { editing = true }) { Icon(Icons.Filled.Tune, "Customize widgets") }
                }
            }
            if (pc == null) item(span = { GridItemSpan(2) }) {
                PccCard { Text("Pair this phone with the PC Control Center agent running on your Windows PC."); Spacer(Modifier.height(8.dp)); Button(onClick = onPair) { Text("Pair a PC") } }
            }
            items(settings.homeWidgets, key = { it }, span = { w -> GridItemSpan(if (w in setOf("network", "storage", "system", "processes")) 2 else 1) }) { w ->
                Widget(w, hw, sys, stale)
            }
            item(span = { GridItemSpan(2) }) { Spacer(Modifier.height(80.dp)) }
        }
        ExtendedFloatingActionButton(onClick = onOpenAi, icon = { Icon(Icons.Filled.AutoAwesome, null) }, text = { Text("Ask AI") },
            modifier = Modifier.align(Alignment.BottomEnd).padding(Tokens.pad))
    }
    if (editing) WidgetEditor(settings.homeWidgets) { editing = false }
}

@Composable
private fun Widget(id: String, hw: JsonObject?, sys: JsonObject?, stale: Boolean) {
    when (id) {
        "cpu" -> hw.reading("cpu", "usage").let { MetricTile("CPU · ${hw.at("cpu", "name").str() ?: "—"}", it.value, it.unit, reason = it.reason, stale = stale, warnAt = 90.0) }
        "gpu" -> hw.reading("gpu", "usage").let { MetricTile("GPU · ${hw.at("gpu", "name").str() ?: "—"}", it.value, it.unit, reason = it.reason, stale = stale, warnAt = 95.0) }
        "ram" -> hw.reading("ram", "usage").let { r ->
            val used = hw.reading("ram", "used").value; val total = hw.reading("ram", "total").value
            MetricTile("RAM" + if (used != null && total != null) " · %.1f/%.0f GB".format(used, total) else "", r.value, r.unit, reason = r.reason, stale = stale, warnAt = 90.0)
        }
        "cpu_temp" -> hw.reading("cpu", "temperature").let { MetricTile("CPU temp", it.value, it.unit, reason = it.reason, max = 100.0, stale = stale, warnAt = 85.0) }
        "gpu_temp" -> hw.reading("gpu", "temperature").let { MetricTile("GPU temp", it.value, it.unit, reason = it.reason, max = 100.0, stale = stale, warnAt = 85.0) }
        "network" -> PccCard {
            Text("NETWORK", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            val nets = sys.at("network") as? JsonArray
            if (nets.isNullOrEmpty()) Text("n/a", color = Tokens.muted)
            nets?.take(3)?.forEach { n ->
                val ips = (n.at("addresses") as? JsonArray)?.joinToString { it.str().orEmpty() }.orEmpty()
                KeyValue(n.at("name").str() ?: "?", "↓ %.0f KB/s  ↑ %.0f KB/s".format(n.at("downloadKBps").num() ?: 0.0, n.at("uploadKBps").num() ?: 0.0))
                if (ips.isNotEmpty()) Text(ips, style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
            }
        }
        "storage" -> PccCard {
            Text("STORAGE", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            val disks = sys.at("disks") as? JsonArray
            if (disks.isNullOrEmpty()) Text("n/a", color = Tokens.muted)
            disks?.forEach { d ->
                KeyValue("${d.at("name").str()} ${d.at("label").str().orEmpty()}", "%.0f GB free of %.0f GB".format(d.at("freeGB").num() ?: 0.0, d.at("totalGB").num() ?: 0.0))
            }
        }
        "system" -> PccCard {
            Text("SYSTEM", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            KeyValue("Computer", sys.at("machineName").str() ?: "—")
            KeyValue("OS", sys.at("os").str() ?: "—")
            val up = sys.at("uptimeSeconds").num()?.toLong()
            KeyValue("Uptime", up?.let { "%dd %02dh %02dm".format(it / 86400, it % 86400 / 3600, it % 3600 / 60) } ?: "—")
            KeyValue("Threads", sys.at("logicalProcessors").num()?.toInt()?.toString() ?: "—")
        }
        "processes" -> TopProcesses()
    }
}

@Composable
private fun TopProcesses() {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    var rows by remember { mutableStateOf<JsonArray?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    fun load() = scope.launch {
        val r = c.engine.execute(com.pcc.core.model.Actions.of("process.list", "Top processes", "sortBy" to "memory", "limit" to 6))
        if (r.isSuccess) { rows = r.data as? JsonArray; error = null } else error = r.message
    }
    LaunchedEffect(Unit) { load() }
    PccCard {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("TOP PROCESSES (RAM)", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(1f))
            TextButton(onClick = { load() }) { Text("Refresh") }
        }
        error?.let { Text(it, color = Tokens.muted) }
        rows?.forEach { p -> KeyValue(p.at("name").str() ?: "?", "%.0f MB · %.1f%% CPU".format(p.at("memoryMB").num() ?: 0.0, p.at("cpuPercent").num() ?: 0.0)) }
    }
}

@Composable
private fun WidgetEditor(current: List<String>, onDone: () -> Unit) {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    var list by remember { mutableStateOf(current) }
    AlertDialog(onDismissRequest = onDone, title = { Text("Home widgets") },
        text = {
            Column {
                (list + AppSettings.ALL_WIDGETS.filterNot { it in list }).forEach { w ->
                    val i = list.indexOf(w)
                    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.fillMaxWidth()) {
                        Checkbox(checked = i >= 0, onCheckedChange = { on -> list = if (on) list + w else list - w })
                        Text(labels[w] ?: w, Modifier.weight(1f))
                        if (i >= 0) {
                            IconButton(enabled = i > 0, onClick = { list = list.toMutableList().apply { add(i - 1, removeAt(i)) } }) { Icon(Icons.Filled.ArrowUpward, "Up") }
                            IconButton(enabled = i < list.size - 1, onClick = { list = list.toMutableList().apply { add(i + 1, removeAt(i)) } }) { Icon(Icons.Filled.ArrowDownward, "Down") }
                        }
                    }
                }
            }
        },
        confirmButton = { TextButton(onClick = { scope.launch { c.settings.update { it.copy(homeWidgets = list) } }; onDone() }) { Text("Save") } },
        dismissButton = { TextButton(onClick = onDone) { Text("Cancel") } })
}
