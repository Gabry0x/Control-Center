package com.pcc.app.features.home

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material.icons.rounded.WifiOff
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.data.AppSettings
import com.pcc.app.data.WidgetSize
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.StatusPill

import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.delay
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull

internal fun JsonElement?.at(vararg path: String): JsonElement? = path.fold(this) { e, k -> (e as? JsonObject)?.get(k) }
internal fun JsonElement?.num(): Double? = (this as? JsonPrimitive)?.takeIf { !it.isString }?.doubleOrNull
internal fun JsonElement?.str(): String? = (this as? JsonPrimitive)?.contentOrNull

/** Column span of a widget: SMALL = one cell, LARGE = the whole row (half the row on wide screens). */
private fun widgetSpan(size: WidgetSize, columns: Int) = if (size == WidgetSize.SMALL) 1 else if (columns >= 4) columns / 2 else columns

@Composable
fun HomeScreen(onOpenAi: () -> Unit, onPair: () -> Unit, onSettings: () -> Unit) {
    val c = LocalContainer.current
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val state by c.events.state.collectAsStateWithLifecycle()
    var editing by rememberSaveable { mutableStateOf(false) }
    val pc = settings.activePc

    BoxWithConstraints(Modifier.fillMaxSize()) {
        val columns = when { maxWidth >= 840.dp -> 4; maxWidth >= 600.dp -> 3; else -> 2 }
        LazyVerticalGrid(
            GridCells.Fixed(columns), Modifier.fillMaxSize(),
            contentPadding = PaddingValues(start = Tokens.pad, end = Tokens.pad, top = 8.dp, bottom = 24.dp),
            horizontalArrangement = Arrangement.spacedBy(Tokens.gap), verticalArrangement = Arrangement.spacedBy(Tokens.gap),
        ) {
            item(key = "header", span = { GridItemSpan(maxLineSpan) }) {
                HomeHeader(pc?.name, if (pc == null) null else state, onEdit = { editing = true }, onSettings = onSettings)
            }
            when {
                pc == null -> item(key = "pair", span = { GridItemSpan(maxLineSpan) }) { PairCard(onPair) }
                state != ConnectionState.CONNECTED -> item(key = "conn", span = { GridItemSpan(maxLineSpan) }) {
                    ConnectionBanner(state, c.events.lastError, onRetry = { c.connect() }, onPair = onPair)
                }
            }
            items(settings.homeWidgets, key = { it }, span = { w -> GridItemSpan(widgetSpan(settings.sizeOf(w), maxLineSpan)) }) { w ->
                Box(Modifier.animateItem()) { HomeWidget(w, settings.sizeOf(w), settings, onOpenAi) }
            }
            if (settings.homeWidgets.isEmpty()) item(key = "empty", span = { GridItemSpan(maxLineSpan) }) {
                GlassCard {
                    Text("Your dashboard is empty", style = MaterialTheme.typography.titleMedium)
                    Text("Add widgets to see your PC at a glance.", color = MaterialTheme.colorScheme.onSurfaceVariant)
                    Spacer(Modifier.height(10.dp))
                    Button(onClick = { editing = true }) { Text("Add widgets") }
                }
            }
        }
    }
    if (editing) WidgetEditor(onDone = { editing = false })
}

@Composable
private fun HomeWidget(id: String, size: WidgetSize, settings: AppSettings, onOpenAi: () -> Unit) {
    val large = size == WidgetSize.LARGE
    when (id) {
        "spotify" -> SpotifyWidget(large)
        "cpu", "gpu", "ram", "cpu_temp", "gpu_temp" -> MetricWidget(id, large, settings.showSparklines, settings.showTemperatures, settings.hardwareIntervalMs)
        "disk" -> DiskWidget(large)
        "network" -> NetworkWidget(large, settings.showSparklines)
        "apps" -> ActiveAppsWidget(large)
        "quick" -> QuickControlsWidget(large)
        "equalizer" -> EqualizerWidget(large)
        "ai" -> AiWidget(onOpenAi)
        "storage" -> StorageWidget()
        "system" -> SystemWidget()
        "processes" -> ProcessesWidget()
    }
}

@Composable
private fun HomeHeader(pcName: String?, state: ConnectionState?, onEdit: () -> Unit, onSettings: () -> Unit) {
    Row(Modifier.fillMaxWidth().padding(top = 12.dp, bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        LogoMark()
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text("PC Control Center", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Text(pcName ?: "No PC paired", style = MaterialTheme.typography.headlineSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (state != null) {
                Spacer(Modifier.height(4.dp))
                val (label, color) = when (state) {
                    ConnectionState.CONNECTED -> "Online" to Tokens.ok
                    ConnectionState.CONNECTING -> "Connecting…" to Tokens.warn
                    ConnectionState.UNAUTHORIZED -> "Access revoked" to Tokens.danger
                    ConnectionState.ERROR, ConnectionState.DISCONNECTED -> "Offline" to Tokens.danger
                }
                StatusPill(label, color)
            }
        }
        IconButton(onClick = onEdit) { Icon(Icons.Rounded.Tune, "Customize dashboard") }
        IconButton(onClick = onSettings) { Icon(Icons.Rounded.Settings, "Settings") }
    }
}

@Composable
private fun LogoMark() {
    Box(
        Modifier.size(44.dp).clip(RoundedCornerShape(14.dp)).background(Brush.linearGradient(listOf(Tokens.violet, Tokens.blue, Tokens.cyan))),
        contentAlignment = Alignment.Center,
    ) { Icon(Icons.Rounded.Computer, null, tint = Color.White, modifier = Modifier.size(24.dp)) }
}

@Composable
private fun PairCard(onPair: () -> Unit) {
    GlassCard(tint = Tokens.violet) {
        Text("Connect your PC", style = MaterialTheme.typography.titleLarge)
        Spacer(Modifier.height(4.dp))
        Text("Install the PC Control Center agent on Windows, then scan the QR code from its tray icon.", color = MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.height(14.dp))
        Button(onClick = onPair) { Text("Pair a PC") }
    }
}

@Composable
private fun ConnectionBanner(state: ConnectionState, error: String?, onRetry: () -> Unit, onPair: () -> Unit) {
    // Short CONNECTING phases are normal; only show the banner when it lasts.
    var visible by remember(state) { mutableStateOf(state != ConnectionState.CONNECTING) }
    LaunchedEffect(state) { if (state == ConnectionState.CONNECTING) { delay(1500); visible = true } }
    if (!visible) return
    GlassCard(tint = if (state == ConnectionState.CONNECTING) Tokens.warn else Tokens.danger) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (state == ConnectionState.CONNECTING) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
            else Icon(Icons.Rounded.WifiOff, null, tint = Tokens.danger)
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(when (state) {
                    ConnectionState.CONNECTING -> "Connecting to your PC…"
                    ConnectionState.UNAUTHORIZED -> "This phone is no longer paired"
                    else -> "PC unreachable"
                }, style = MaterialTheme.typography.titleSmall)
                val detail = when (state) {
                    ConnectionState.CONNECTING -> "Make sure the agent is running and both devices are on the same network."
                    ConnectionState.UNAUTHORIZED -> "Pair again from the agent's tray icon."
                    else -> "Retrying automatically." + (error?.let { " ($it)" } ?: "")
                }
                Text(detail, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 3, overflow = TextOverflow.Ellipsis)
            }
            when (state) {
                ConnectionState.UNAUTHORIZED -> TextButton(onClick = onPair) { Text("Pair") }
                ConnectionState.CONNECTING -> {}
                else -> TextButton(onClick = onRetry) { Text("Retry") }
            }
        }
    }
}
