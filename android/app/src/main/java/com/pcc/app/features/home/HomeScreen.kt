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
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.lazy.staggeredgrid.LazyVerticalStaggeredGrid
import androidx.compose.foundation.lazy.staggeredgrid.StaggeredGridCells
import androidx.compose.foundation.lazy.staggeredgrid.StaggeredGridItemSpan
import androidx.compose.foundation.lazy.staggeredgrid.items
import androidx.compose.runtime.CompositionLocalProvider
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
import com.pcc.app.ui.components.LocalFillRowHeight
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.StatusDot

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

/** Equal cells, equal heights: each card stretches to the tallest one in the row; missing cells stay empty. */
@Composable
private fun SmallRow(row: HomeBlock.SmallRow, widget: @Composable (String) -> Unit) {
    Row(Modifier.fillMaxWidth().height(IntrinsicSize.Max), horizontalArrangement = Arrangement.spacedBy(Tokens.gap)) {
        row.widgets.forEach { w ->
            Box(Modifier.weight(1f).fillMaxHeight()) {
                CompositionLocalProvider(LocalFillRowHeight provides true) { widget(w) }
            }
        }
        repeat(row.slots - row.widgets.size) { Spacer(Modifier.weight(1f)) }
    }
}

@Composable
fun HomeScreen(onOpenAi: () -> Unit, onPair: () -> Unit, onSettings: () -> Unit, onOpenSection: (String) -> Unit, onOpenMacros: () -> Unit) {
    val c = LocalContainer.current
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val state by c.events.state.collectAsStateWithLifecycle()
    var editing by rememberSaveable { mutableStateOf(false) }
    val pc = settings.activePc

    BoxWithConstraints(Modifier.fillMaxSize()) {
        val layout = HomeLayout.forWidth(maxWidth)
        val blocks = remember(settings.homeWidgets, settings.widgetSizes, layout) { homeBlocks(settings.homeWidgets, settings::sizeOf, layout) }
        val widget: @Composable (String) -> Unit = { w -> HomeWidget(w, settings.sizeOf(w), settings, onOpenAi, onOpenSection, onOpenMacros) }
        // Masonry: rows of small cards span the full width; larger cards fill the lanes without leaving holes.
        LazyVerticalStaggeredGrid(
            StaggeredGridCells.Fixed(layout.lanes), Modifier.fillMaxSize(),
            contentPadding = PaddingValues(start = Tokens.pad, end = Tokens.pad, top = Tokens.space8, bottom = Tokens.space24),
            horizontalArrangement = Arrangement.spacedBy(Tokens.gap), verticalItemSpacing = Tokens.gap,
        ) {
            item(key = "header", span = StaggeredGridItemSpan.FullLine) {
                HomeHeader(pc?.name, if (pc == null) null else state, onEdit = { editing = true }, onSettings = onSettings)
            }
            when {
                pc == null -> item(key = "pair", span = StaggeredGridItemSpan.FullLine) { PairCard(onPair) }
                state != ConnectionState.CONNECTED -> item(key = "conn", span = StaggeredGridItemSpan.FullLine) {
                    ConnectionBanner(state, c.events.lastError, onRetry = { c.connect() }, onPair = onPair)
                }
            }
            items(blocks, key = { it.key },
                span = { if (it is HomeBlock.SmallRow) StaggeredGridItemSpan.FullLine else StaggeredGridItemSpan.SingleLane }) { block ->
                Box(Modifier.animateItem()) {
                    when (block) {
                        is HomeBlock.Card -> widget(block.widget)
                        is HomeBlock.SmallRow -> SmallRow(block, widget)
                    }
                }
            }
            if (settings.homeWidgets.isEmpty()) item(key = "empty", span = StaggeredGridItemSpan.FullLine) {
                GlassCard {
                    Text("La dashboard è vuota", style = MaterialTheme.typography.titleMedium)
                    Text("Aggiungi i widget per vedere il PC a colpo d'occhio.", color = MaterialTheme.colorScheme.onSurfaceVariant)
                    Spacer(Modifier.height(10.dp))
                    Button(onClick = { editing = true }) { Text("Aggiungi widget") }
                }
            }
        }
    }
    if (editing) WidgetEditor(onDone = { editing = false })
}

@Composable
private fun HomeWidget(id: String, size: WidgetSize, settings: AppSettings, onOpenAi: () -> Unit, onOpenSection: (String) -> Unit, onOpenMacros: () -> Unit) {
    val large = size == WidgetSize.LARGE
    when (id) {
        "spotify" -> SpotifyWidget(large)
        "cpu", "gpu", "ram", "cpu_temp", "gpu_temp" -> MetricWidget(id, large, settings.showSparklines, settings.showTemperatures, settings.hardwareIntervalMs)
        "disk" -> DiskWidget(large)
        "network" -> NetworkWidget(large, settings.showSparklines)
        "apps" -> ActiveAppsWidget(large)
        "quick" -> QuickControlsWidget(large)
        "equalizer" -> EqualizerWidget(large)
        "sonar" -> SonarWidget(large)
        "shortcuts" -> ShortcutsWidget(onOpenSection, onOpenMacros)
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
        // As in the reference design: app name as the title, "● Connesso · <PC>" underneath.
        Column(Modifier.weight(1f)) {
            Text("PC Control Center", style = MaterialTheme.typography.titleLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Spacer(Modifier.height(2.dp))
            val (label, color) = when (state) {
                null -> "Nessun PC associato" to Tokens.muted
                ConnectionState.CONNECTED -> "Connesso" to Tokens.ok
                ConnectionState.CONNECTING -> "Connessione…" to Tokens.warn
                ConnectionState.UNAUTHORIZED -> "Accesso revocato" to Tokens.danger
                ConnectionState.ERROR, ConnectionState.DISCONNECTED -> "Offline" to Tokens.danger
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                StatusDot(color)
                Spacer(Modifier.width(6.dp))
                Text(label + (pcName?.let { " · $it" } ?: ""), style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
        IconButton(onClick = onEdit) { Icon(Icons.Rounded.Tune, "Personalizza la dashboard") }
        IconButton(onClick = onSettings) { Icon(Icons.Rounded.Settings, "Impostazioni") }
    }
}

@Composable
private fun LogoMark() {
    Box(
        Modifier.size(44.dp).clip(RoundedCornerShape(14.dp)).background(Brush.linearGradient(listOf(Tokens.violet, Tokens.cyan, Tokens.cyan))),
        contentAlignment = Alignment.Center,
    ) { Icon(Icons.Rounded.Computer, null, tint = Color.White, modifier = Modifier.size(24.dp)) }
}

@Composable
private fun PairCard(onPair: () -> Unit) {
    GlassCard(tint = Tokens.violet) {
        Text("Collega il tuo PC", style = MaterialTheme.typography.titleLarge)
        Spacer(Modifier.height(4.dp))
        Text("Installa l'agent PC Control Center su Windows, poi scansiona il QR code dalla sua icona nell'area di notifica.", color = MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.height(14.dp))
        Button(onClick = onPair) { Text("Associa un PC") }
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
                    ConnectionState.CONNECTING -> "Connessione al PC…"
                    ConnectionState.UNAUTHORIZED -> "Questo telefono non è più associato"
                    else -> "PC non raggiungibile"
                }, style = MaterialTheme.typography.titleSmall)
                val detail = when (state) {
                    ConnectionState.CONNECTING -> "Controlla che l'agent sia avviato e che i due dispositivi siano sulla stessa rete."
                    ConnectionState.UNAUTHORIZED -> "Associalo di nuovo dall'icona dell'agent."
                    else -> "Nuovo tentativo automatico." + (error?.let { " ($it)" } ?: "")
                }
                Text(detail, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 3, overflow = TextOverflow.Ellipsis)
            }
            when (state) {
                ConnectionState.UNAUTHORIZED -> TextButton(onClick = onPair) { Text("Associa") }
                ConnectionState.CONNECTING -> {}
                else -> TextButton(onClick = onRetry) { Text("Riprova") }
            }
        }
    }
}
