package com.pcc.app.data

import com.pcc.core.agent.PairedPc
import com.pcc.core.ai.AiSettings
import com.pcc.core.ai.ChatMessage
import com.pcc.core.ai.ConversationStore
import com.pcc.core.dashboard.DashboardState
import com.pcc.core.dashboard.Span
import com.pcc.core.dashboard.WidgetCatalog
import com.pcc.core.engine.ActionLog
import com.pcc.core.engine.ActionLogEntry
import com.pcc.core.geo.SavedLocation
import com.pcc.core.model.ActionJson
import com.pcc.core.model.Workspace
import com.pcc.core.security.AiPolicy
import com.pcc.core.workspace.WorkspaceStore
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.serialization.KSerializer
import kotlinx.serialization.Serializable
import kotlinx.serialization.builtins.ListSerializer
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

@Serializable
enum class ThemeMode { SYSTEM, DARK, LIGHT }

/** Dashboard card size before 2.5.0 (SMALL: half the phone width, LARGE: full width). Read only to migrate old layouts. */
@Serializable
enum class WidgetSize { SMALL, LARGE }

@Serializable
data class AppSettings(
    val theme: ThemeMode = ThemeMode.DARK,
    val accent: String = DEFAULT_ACCENT,
    /** Button corner radius / density scale for the dashboard (0.8 compact … 1.2 large). */
    val componentScale: Float = 1f,
    val hardwareIntervalMs: Int = 3000,
    val pcs: List<PairedPc> = emptyList(),
    val activePcId: String? = null,
    val ai: AiSettings = AiSettings(),
    val aiPolicy: AiPolicy = AiPolicy(),
    val homeWidgets: List<String> = DEFAULT_WIDGETS,
    /** Per-widget size chosen by the user; widgets not listed use [defaultSize]. */
    val widgetSizes: Map<String, WidgetSize> = emptyMap(),
    /** Free-form dashboard (2.5.0+): positions, sizes and per-widget options. Null until first edited: derived from [homeWidgets]. */
    val dashboard: DashboardState? = null,
    val showSparklines: Boolean = true,
    val showTemperatures: Boolean = true,
    /** Client ID of the user's own Spotify developer app (not a secret: PKCE needs no client secret). */
    val spotifyClientId: String? = null,
    /** Last position found by the phone (shown at start-up and when it cannot be located again). */
    val location: SavedLocation? = null,
    /** Country chosen by hand for the map (ISO code); null = automatic from the phone's position. */
    val manualCountry: String? = null,
    /** Light HUD animations (map scan line, position pulse, now-playing ring). Off = everything static. */
    val hudEffects: Boolean = true,
    /** Schermo sempre acceso (4.2.1): the phone never sleeps while the app is open; the screen dims after [dimAfterSeconds] without touches. */
    val keepScreenOn: Boolean = false,
    /** Seconds without touches before the screen drops to the lowest brightness (only with [keepScreenOn]). */
    val dimAfterSeconds: Int = 60,
    /** The location permission was asked once automatically; after that only from the map's button. */
    val locationPermissionAsked: Boolean = false,
    /** Last weather shown next to the clock (Open-Meteo), so it appears at once at start-up. */
    val weather: com.pcc.core.weather.WeatherNow? = null,
    /** Settings layout version, for one-time migrations in [SettingsStore.load]. Files written before it existed read as 0. */
    val uiVersion: Int = 0,
    /**
     * This device is set up and leaves a copy of its settings on the PC for a new device (2.11.1). False only on a
     * fresh install until its first connection, when it takes the settings left by another device instead.
     */
    val profileShared: Boolean = false,
) {
    val activePc: PairedPc? get() = pcs.firstOrNull { it.agentId == activePcId } ?: pcs.firstOrNull()

    fun sizeOf(widget: String): WidgetSize = widgetSizes[widget] ?: defaultSize(widget)

    /** The dashboard to show: the saved one, or one built from the pre-2.5.0 list and S/L sizes. */
    fun dashboardState(): DashboardState = dashboard
        ?: if (homeWidgets == DEFAULT_WIDGETS) DashboardState.defaults() else DashboardState.fromWidgets(homeWidgets, ::legacySpan)

    /** Saves [d]; [homeWidgets] mirrors its widgets so older versions still find them. */
    fun withDashboard(d: DashboardState): AppSettings = copy(dashboard = d, homeWidgets = d.widgetIds)

    fun sparklineFor(widget: String): Boolean = dashboard?.optionsOf(widget)?.sparkline ?: showSparklines
    fun temperatureFor(widget: String): Boolean = dashboard?.optionsOf(widget)?.temperature ?: showTemperatures

    /** SMALL was half the phone width (2×2 cells); LARGE was the full width at the widget's usual height. */
    private fun legacySpan(widget: String): Span {
        val rules = WidgetCatalog.rulesOrDefault(widget)
        return if (sizeOf(widget) == WidgetSize.SMALL) rules.clamp(2, rules.min.h.coerceAtLeast(2), 4)
        else rules.clamp(4, rules.default.h, 4)
    }

    companion object {
        const val DEFAULT_ACCENT = "#8555F2"
        const val CURRENT_UI_VERSION = 6
        /** Default accents of earlier versions, replaced by the current one. */
        private val OLD_DEFAULT_ACCENTS = setOf("#5B8DEF", "#7C5CFF")
        /** Default layouts of earlier versions: an untouched one is replaced by the current default. */
        private val V1_DEFAULT_WIDGETS = listOf("cpu", "ram", "gpu", "cpu_temp", "gpu_temp", "network", "storage", "system")
        private val V2_DEFAULT_WIDGETS = listOf("spotify", "cpu", "ram", "gpu", "disk", "quick", "network", "apps", "equalizer", "ai")
        private val V3_DEFAULT_WIDGETS = listOf("cpu", "ram", "gpu", "disk", "spotify", "shortcuts", "quick", "apps", "network", "sonar")
        /** Gemini ids retired by Google, mapped to their replacement. */
        private val RETIRED_MODELS = mapOf("gemini-2.5-flash" to "gemini-3.8-flash")

        val ALL_WIDGETS = listOf("pc", "mail", "calendar", "brief", "notes", "automations", "map", "clock", "cpu", "ram", "gpu", "disk", "spotify", "shortcuts", "sonar", "quick", "network", "apps", "equalizer",
            "cpu_temp", "gpu_temp", "storage", "system", "processes", "smarthome", "remote", "jarvis", "pc_temps", "fans")
        /** The widgets of [DashboardState.defaults]. */
        val DEFAULT_WIDGETS = DashboardState.PHONE_ORDER
        private val LARGE_BY_DEFAULT = setOf("pc", "mail", "calendar", "brief", "notes", "automations", "map", "spotify", "shortcuts", "sonar", "network", "apps", "quick", "equalizer", "storage", "system", "processes", "smarthome", "remote", "pc_temps", "fans")
        /** Widgets that have only one sensible size. */
        val FIXED_SIZE = setOf("shortcuts")

        fun defaultSize(widget: String) = if (widget in LARGE_BY_DEFAULT) WidgetSize.LARGE else WidgetSize.SMALL

        /** One-time upgrade of settings written by older versions: dashboard layout, palette, retired AI models. */
        fun migrate(s: AppSettings): AppSettings {
            if (s.uiVersion >= CURRENT_UI_VERSION) return s
            val older = migrateTo5(s)
            // 4.5.0: the redesigned Home. Widgets the user had added are kept, after the new arrangement.
            val had = older.dashboard?.widgetIds ?: older.homeWidgets
            return older.withDashboard(DashboardState.redesigned(had, older.dashboard?.options.orEmpty())).copy(uiVersion = CURRENT_UI_VERSION)
        }

        private fun migrateTo5(s: AppSettings): AppSettings {
            if (s.uiVersion >= 5) return s
            // 2.11.1: a device already paired before this version is set up: it shares its settings, never replaces them.
            val shared = s.profileShared || s.pcs.isNotEmpty()
            if (s.uiVersion == 4) return s.copy(uiVersion = 5, profileShared = shared)
            if (s.uiVersion == 3) return addMapAndClock(s).copy(uiVersion = 5, profileShared = shared)
            val widgets = when (s.homeWidgets) {
                V1_DEFAULT_WIDGETS, V2_DEFAULT_WIDGETS -> DEFAULT_WIDGETS
                // A customized layout is kept: Sonar replaces the Equalizer APO card, new widgets are appended.
                else -> (s.homeWidgets.map { if (it == "equalizer") "sonar" else it } + DEFAULT_WIDGETS).filter { it in ALL_WIDGETS }.distinct()
            }
            val ai = RETIRED_MODELS[s.ai.model]?.takeIf { s.ai.provider == com.pcc.core.ai.ProviderType.GEMINI }?.let { s.ai.copy(model = it) } ?: s.ai
            return s.copy(
                accent = if (s.accent.uppercase() in OLD_DEFAULT_ACCENTS) DEFAULT_ACCENT else s.accent,
                homeWidgets = widgets,
                ai = ai,
                uiVersion = 5,
                profileShared = shared,
            )
        }

        /**
         * 2.6.0: the holographic map and the clock join the dashboard. The untouched default becomes the new default
         * layout; an arranged dashboard keeps every widget where it was, moved down below the map and clock.
         */
        private fun addMapAndClock(s: AppSettings): AppSettings {
            val d = s.dashboard
            return when {
                d == null && s.homeWidgets == V3_DEFAULT_WIDGETS -> s.copy(homeWidgets = DEFAULT_WIDGETS)
                d == null -> s.copy(homeWidgets = (listOf("map", "clock") + s.homeWidgets).distinct())
                else -> s.withDashboard(d.insertAtTop("clock", Span(3, 3)).insertAtTop("map", Span(6, 4)))
            }
        }
    }
}

/** Atomic JSON file (write to temp, then rename) so a crash never leaves a half-written config. */
internal class JsonFile<T>(private val file: File, private val serializer: KSerializer<T>) {
    suspend fun read(): T? = withContext(Dispatchers.IO) {
        if (!file.exists()) null else runCatching { ActionJson.json.decodeFromString(serializer, file.readText()) }.getOrNull()
    }

    suspend fun write(value: T) = withContext(Dispatchers.IO) {
        file.parentFile?.mkdirs()
        val tmp = File(file.parentFile, file.name + ".tmp")
        tmp.writeText(ActionJson.pretty.encodeToString(serializer, value))
        if (!tmp.renameTo(file)) { file.delete(); tmp.renameTo(file) }
    }
}

class FileWorkspaceStore(dir: File) : WorkspaceStore {
    private val file = JsonFile(File(dir, "workspace.json"), Workspace.serializer())
    private val backups = File(dir, "backups")

    override suspend fun load() = file.read()
    override suspend fun save(workspace: Workspace) = file.write(workspace)

    /** Keeps the last 10 daily snapshots for restore. */
    suspend fun backup(workspace: Workspace) = withContext(Dispatchers.IO) {
        backups.mkdirs()
        val name = "workspace-" + SimpleDateFormat("yyyyMMdd", Locale.US).format(Date()) + ".json"
        File(backups, name).writeText(ActionJson.pretty.encodeToString(Workspace.serializer(), workspace))
        backups.listFiles()?.sortedByDescending { it.name }?.drop(10)?.forEach { it.delete() }
    }

    fun listBackups(): List<File> = backups.listFiles()?.sortedByDescending { it.name }.orEmpty()
}

class SettingsStore(dir: File) {
    private val file = JsonFile(File(dir, "settings.json"), AppSettings.serializer())
    private val _state = MutableStateFlow(AppSettings())
    val state: StateFlow<AppSettings> = _state.asStateFlow()
    val current get() = _state.value

    suspend fun load() {
        val stored = file.read()
        // Widgets that no longer exist (e.g. the removed JARVIS card "ai") are dropped from saved layouts.
        _state.value = stored?.let(AppSettings::migrate)?.let { s -> s.copy(homeWidgets = s.homeWidgets.filter { it in AppSettings.ALL_WIDGETS }) }
            ?: AppSettings(uiVersion = AppSettings.CURRENT_UI_VERSION)
        if (stored != null && stored != _state.value) file.write(_state.value)
    }

    private val writeLock = Mutex()

    /** Applies [transform] atomically and persists. Writes are serialized so rapid edits cannot interleave on disk. */
    suspend fun update(transform: (AppSettings) -> AppSettings) {
        _state.update(transform)
        writeLock.withLock { file.write(_state.value) }
    }
}

class FileConversationStore(dir: File) : ConversationStore {
    private val file = JsonFile(File(dir, "conversation.json"), ListSerializer(ChatMessage.serializer()))
    override suspend fun load() = file.read().orEmpty()
    override suspend fun save(messages: List<ChatMessage>) = file.write(messages.takeLast(200))
}

/**
 * Diagnostic log (connections, actions, AI tool calls, errors). Parameters are not stored for AI-sourced
 * actions with free text, and secrets never reach this log because they never enter action parameters.
 */
class DiagnosticsLog(dir: File, private val capacity: Int = 1000) : ActionLog {
    private val file = File(dir, "diagnostics.log")
    private val _lines = MutableStateFlow<List<String>>(emptyList())
    val lines: StateFlow<List<String>> = _lines.asStateFlow()
    private val fmt = SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US)

    init { runCatching { if (file.exists()) _lines.value = file.readLines().takeLast(capacity).reversed() } }

    fun info(category: String, message: String) = append("${fmt.format(Date())} [$category] $message")

    override fun record(entry: ActionLogEntry) =
        append("${fmt.format(Date(entry.timestamp))} [action/${entry.source.name.lowercase()}] ${entry.type} ${entry.name ?: ""} → ${entry.status.name.lowercase()}: ${entry.message}")

    @Synchronized
    private fun append(line: String) {
        val clean = line.replace('\n', ' ').take(500)
        _lines.value = (listOf(clean) + _lines.value).take(capacity)
        runCatching {
            file.appendText(clean + "\n")
            if (file.length() > 512 * 1024) file.writeText(_lines.value.reversed().joinToString("\n", postfix = "\n"))
        }
    }

    fun exportText(): String = _lines.value.reversed().joinToString("\n")
}
