package com.pcc.app.features.home

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.DashboardCustomize
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.SnackbarDuration
import androidx.compose.material3.SnackbarResult
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.layout.onGloballyPositioned
import com.pcc.app.LocalSnackbar
import com.pcc.core.dashboard.DashboardGrid
import com.pcc.core.dashboard.GridItem
import com.pcc.core.dashboard.WidgetCatalog
import kotlinx.coroutines.launch
import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material.icons.rounded.WifiOff
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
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
import androidx.compose.material3.IconButton
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.data.AppSettings
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.PcOffGate
import com.pcc.app.ui.components.AuroraHologram
import com.pcc.app.ui.components.AuroraMode
import com.pcc.core.home.Greeting
import com.pcc.app.ui.components.GlassCard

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

/** Widgets at least this many columns wide use their roomy layout (bigger figures, more rows, extra details). */
private const val WIDE = 4

@Composable
fun HomeScreen(onPair: () -> Unit, onSettings: () -> Unit, onOpenSection: (String) -> Unit, onOpenMacros: () -> Unit, onSmartHome: () -> Unit = {}, onJarvis: () -> Unit = {},
               onNotes: () -> Unit = {}, onBrief: () -> Unit = {}, onPhrases: () -> Unit = {}) {
    val c = LocalContainer.current
    val settings by c.settings.state.collectAsStateWithLifecycle()
    val state by c.events.state.collectAsStateWithLifecycle()
    val route by c.route.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var editing by rememberSaveable { mutableStateOf(false) }
    var library by rememberSaveable { mutableStateOf(false) }
    var preferences by rememberSaveable { mutableStateOf(false) }
    var settingsFor by rememberSaveable { mutableStateOf<String?>(null) }
    var focusId by remember { mutableStateOf<String?>(null) }
    val pc = settings.activePc
    val scroll = rememberScrollState()
    val viewport = remember { ViewportRef() }
    BackHandler(enabled = editing) { editing = false }

    /** Every change is saved at once (atomic write of settings.json), so nothing is lost if the app is closed. */
    fun save(transform: (AppSettings) -> AppSettings) { scope.launch { c.settings.update(transform) } }

    HomeRefresh()
    val pcOff by c.pcOff.collectAsStateWithLifecycle()
    val spotifyOnPhone by c.spotify.connected.collectAsStateWithLifecycle()
    BoxWithConstraints(Modifier.fillMaxSize().onGloballyPositioned { viewport.coords = it }) {
        val columns = DashboardGrid.columnsFor(maxWidth.value)
        val dashboard = remember(settings.dashboard, settings.homeWidgets, settings.widgetSizes) { settings.dashboardState() }
        val items = remember(dashboard, columns) { dashboard.layoutFor(columns) }

        fun saveLayout(layout: List<GridItem>) = save { s -> s.withDashboard(s.dashboardState().withLayout(columns, layout)) }
        fun remove(id: String) {
            val before = settings
            save { s -> s.withDashboard(s.dashboardState().remove(id)) }
            scope.launch {
                val r = snackbar.showSnackbar("${WidgetCatalog[id]?.name ?: id} rimosso dalla dashboard", actionLabel = "Annulla", duration = SnackbarDuration.Short)
                if (r == SnackbarResult.ActionPerformed) save { s -> s.copy(dashboard = before.dashboard, homeWidgets = before.homeWidgets) }
            }
        }

        Column(
            Modifier.fillMaxSize().verticalScroll(scroll)
                .padding(start = Tokens.pad, end = Tokens.pad, top = Tokens.space8, bottom = Tokens.space24),
            verticalArrangement = Arrangement.spacedBy(Tokens.gap),
        ) {
            AnimatedContent(editing, transitionSpec = { fadeIn(tween(200)) togetherWith fadeOut(tween(150)) }, label = "header") { edit ->
                if (edit) EditBar(onAdd = { library = true }, onPreferences = { preferences = true }, onDone = { editing = false })
                else HomeHeader(pc?.name, if (pc == null) null else state, away = route == com.pcc.app.ConnectionRoute.AWAY, settings.weather,
                    onEdit = { editing = true }, onSettings = onSettings, onJarvis = onJarvis)
            }
            when {
                pc == null -> PairCard(onPair)
                state != ConnectionState.CONNECTED -> ConnectionBanner(state, c.events.lastError, hasAway = pc.remoteHost != null, onRetry = { c.connect() }, onPair = onPair)
                else -> MainPcBanner()
            }
            DashboardGridView(
                items = items, columns = columns, editing = editing, scroll = scroll, viewport = viewport,
                focusId = focusId, onFocusDone = { focusId = null },
                onEnterEdit = { editing = true },
                onCommit = ::saveLayout,
                onRemove = ::remove,
                onSettings = { settingsFor = it },
            ) { item ->
                // Spotify linked on the phone drives the player by itself, also with the PC off.
                val off = !editing && pcOff != null && item.id in PC_WIDGETS && !(item.id == "spotify" && spotifyOnPhone)
                PcOffGate(off) { HomeWidget(item, settings, onOpenSection, onOpenMacros, onSmartHome, onJarvis, onNotes, onBrief, onPhrases) }
            }
            if (items.isEmpty()) GlassCard {
                Text("La dashboard è vuota", style = MaterialTheme.typography.titleMedium)
                Text("Aggiungi i widget per vedere il PC a colpo d'occhio.", color = MaterialTheme.colorScheme.onSurfaceVariant)
                Spacer(Modifier.height(10.dp))
                Button(onClick = { editing = true; library = true }) { Text("Aggiungi widget") }
            }
        }

        if (library) WidgetLibrarySheet(
            onDashboard = items.mapTo(HashSet()) { it.id },
            onAdd = { id, span ->
                save { s -> s.withDashboard(s.dashboardState().add(id, span, columns)) }
                library = false
                focusId = id
            },
            onDismiss = { library = false },
        )
        settingsFor?.let { id ->
            val item = items.firstOrNull { it.id == id }
            LaunchedEffect(item == null) { if (item == null) settingsFor = null }
            if (item != null) WidgetSettingsSheet(
                item, columns, dashboard.optionsOf(id), settings.showSparklines, settings.showTemperatures,
                onResize = { span -> saveLayout(DashboardGrid.resize(items, id, span.w, span.h, WidgetCatalog.rulesOrDefault(id), columns)) },
                onOptions = { o -> save { s -> s.withDashboard(s.dashboardState().withOptions(id, o)) } },
                onRemove = { settingsFor = null; remove(id) },
                onDismiss = { settingsFor = null },
            )
        }
    }
    if (preferences) DashboardPreferencesSheet(
        settings.showSparklines, settings.showTemperatures,
        onSparklines = { on -> save { it.copy(showSparklines = on) } },
        onTemperatures = { on -> save { it.copy(showTemperatures = on) } },
        onReset = {
            val before = settings
            save { it.copy(dashboard = null, homeWidgets = AppSettings.DEFAULT_WIDGETS, widgetSizes = emptyMap(), showSparklines = true, showTemperatures = true) }
            preferences = false
            scope.launch {
                val r = snackbar.showSnackbar("Layout predefinito ripristinato", actionLabel = "Annulla", duration = SnackbarDuration.Short)
                if (r == SnackbarResult.ActionPerformed) save { before }
            }
        },
        onDismiss = { preferences = false },
        effects = settings.hudEffects,
        onEffects = { on -> save { it.copy(hudEffects = on) } },
    )
}

/** Widgets that show or command the main PC: grey while it is off (only happens with the Linux server). */
private val PC_WIDGETS = setOf("pc", "cpu", "gpu", "ram", "cpu_temp", "gpu_temp", "disk", "network", "apps", "quick", "equalizer",
    "sonar", "storage", "pc_temps", "fans", "system", "processes", "spotify")

/** Toolbar shown instead of the header while the dashboard is being customized. */
@Composable
private fun EditBar(onAdd: () -> Unit, onPreferences: () -> Unit, onDone: () -> Unit) {
    GlassCard(neonBorder = true, contentPadding = PaddingValues(horizontal = 14.dp, vertical = 12.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Rounded.DashboardCustomize, null, tint = Tokens.cyan)
            Spacer(Modifier.width(10.dp))
            Column(Modifier.weight(1f)) {
                Text("Personalizza dashboard", style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text("Tieni premuto e trascina per spostare. Trascina i bordi per ridimensionare.", style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
        Spacer(Modifier.height(10.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            Button(onClick = onAdd, contentPadding = PaddingValues(horizontal = 14.dp)) {
                Icon(Icons.Rounded.Add, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Aggiungi widget", maxLines = 1)
            }
            IconButton(onClick = onPreferences) { Icon(Icons.Rounded.Tune, "Preferenze di visualizzazione") }
            Spacer(Modifier.weight(1f))
            FilledTonalButton(onClick = onDone) { Text("Fatto") }
        }
    }
}

@Composable
private fun HomeWidget(item: GridItem, settings: AppSettings, onOpenSection: (String) -> Unit, onOpenMacros: () -> Unit, onSmartHome: () -> Unit, onJarvis: () -> Unit,
                       onNotes: () -> Unit, onBrief: () -> Unit, onPhrases: () -> Unit) {
    val id = item.id
    val large = item.w >= WIDE
    when (id) {
        "pc" -> PcWidget(settings.temperatureFor(id))
        "mail" -> MailWidget(listHeight = (item.h * 92 - 82).coerceIn(90, 640).dp)
        "calendar" -> CalendarWidget(listHeight = (item.h * 92 - 82).coerceIn(90, 640).dp)
        "brief" -> BriefWidget(onBrief)
        "notes" -> NotesWidget(height = (item.h * 80 - 100).coerceIn(90, 480), onNotes)
        "automations" -> AutomationsWidget(rows = (item.h - 1).coerceIn(1, 8), onPhrases)
        "map" -> MapWidget(large = item.w >= 5 && item.h >= 4)
        "clock" -> ClockWidget()
        "spotify" -> SpotifyWidget(large && item.h >= 4)
        "cpu", "gpu", "ram", "cpu_temp", "gpu_temp" -> MetricWidget(id, large, settings.sparklineFor(id), settings.temperatureFor(id), settings.hardwareIntervalMs)
        "disk" -> DiskWidget(large)
        "network" -> NetworkWidget(large, settings.sparklineFor(id))
        "apps" -> ActiveAppsWidget(large, rows = (item.h * 2 - 3).coerceIn(2, 12))
        "quick" -> QuickControlsWidget(large)
        "equalizer" -> EqualizerWidget(large)
        "sonar" -> SonarWidget(large)
        "shortcuts" -> ShortcutsWidget(onOpenSection, onOpenMacros, compact = !large)
        "storage" -> StorageWidget()
        "pc_temps" -> PcTemperaturesWidget(rows = (item.h * 2 - 1).coerceIn(3, 16))
        "fans" -> FansWidget(rows = (item.h * 2 - 1).coerceIn(3, 16), large = large)
        "system" -> SystemWidget()
        "processes" -> ProcessesWidget(limit = (item.h * 2 - 2).coerceIn(3, 14))
        "smarthome" -> SmartHomeWidget(large = item.w >= 6, onManage = onSmartHome)
        "remote" -> RemoteWidget(onManage = onSmartHome)
        "jarvis" -> JarvisWidget(onJarvis, tall = item.h >= 2)
    }
}

@Composable
private fun HomeHeader(pcName: String?, state: ConnectionState?, away: Boolean, weather: com.pcc.core.weather.WeatherNow?,
                       onEdit: () -> Unit, onSettings: () -> Unit, onJarvis: () -> Unit) {
    val (label, color) = when (state) {
        null -> "Nessun PC associato" to Tokens.muted
        ConnectionState.CONNECTED -> "Aurora è pronta" + (if (away) " · connesso da remoto" else "") to Tokens.ok
        ConnectionState.CONNECTING -> "Connessione…" to Tokens.warn
        ConnectionState.UNAUTHORIZED -> "Accesso revocato" to Tokens.danger
        ConnectionState.ERROR, ConnectionState.DISCONNECTED -> "PC offline" to Tokens.danger
    }
    val now = rememberNow()
    HomeTop(Greeting.of(now.hour), label + (pcName?.let { " · $it" } ?: ""), color, now, weather, onEdit, onSettings, onJarvis) { modifier ->
        AuroraHologram(AuroraMode.STANDBY, { 0f }, modifier)
    }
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
private fun ConnectionBanner(state: ConnectionState, error: String?, hasAway: Boolean, onRetry: () -> Unit, onPair: () -> Unit) {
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
                    ConnectionState.CONNECTING -> if (hasAway) "Controlla che l'agent sia avviato e, fuori casa, che Tailscale sia attivo sul telefono."
                        else "Controlla che l'agent sia avviato e che i due dispositivi siano sulla stessa rete."
                    ConnectionState.UNAUTHORIZED -> "Associalo di nuovo dall'icona dell'agent."
                    else -> (if (hasAway) "Fuori casa serve Tailscale attivo sul telefono. " else "") + "Nuovo tentativo automatico." + (error?.let { " ($it)" } ?: "")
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
