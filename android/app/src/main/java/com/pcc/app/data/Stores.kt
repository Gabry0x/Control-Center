package com.pcc.app.data

import com.pcc.core.agent.PairedPc
import com.pcc.core.ai.AiSettings
import com.pcc.core.ai.ChatMessage
import com.pcc.core.ai.ConversationStore
import com.pcc.core.engine.ActionLog
import com.pcc.core.engine.ActionLogEntry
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

/** Dashboard card size: SMALL is one grid cell (half the width on a phone), LARGE spans the row. */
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
    val showSparklines: Boolean = true,
    val showTemperatures: Boolean = true,
    /** Settings layout version, for one-time migrations in [SettingsStore.load]. Files written before it existed read as 0. */
    val uiVersion: Int = 0,
) {
    val activePc: PairedPc? get() = pcs.firstOrNull { it.agentId == activePcId } ?: pcs.firstOrNull()

    fun sizeOf(widget: String): WidgetSize = widgetSizes[widget] ?: defaultSize(widget)

    companion object {
        const val DEFAULT_ACCENT = "#7C5CFF"
        const val CURRENT_UI_VERSION = 2
        private const val OLD_DEFAULT_ACCENT = "#5B8DEF"
        private val OLD_DEFAULT_WIDGETS = listOf("cpu", "ram", "gpu", "cpu_temp", "gpu_temp", "network", "storage", "system")

        val ALL_WIDGETS = listOf("spotify", "cpu", "gpu", "ram", "disk", "quick", "apps", "network", "equalizer", "ai",
            "cpu_temp", "gpu_temp", "storage", "system", "processes")
        val DEFAULT_WIDGETS = listOf("spotify", "cpu", "ram", "gpu", "disk", "quick", "network", "apps", "equalizer", "ai")
        private val LARGE_BY_DEFAULT = setOf("spotify", "network", "apps", "quick", "equalizer", "ai", "storage", "system", "processes")
        /** Widgets that have only one sensible size. */
        val FIXED_SIZE = setOf("ai")

        fun defaultSize(widget: String) = if (widget in LARGE_BY_DEFAULT) WidgetSize.LARGE else WidgetSize.SMALL

        /** One-time upgrade of settings written by older versions: new dashboard layout and palette. */
        fun migrate(s: AppSettings): AppSettings {
            if (s.uiVersion >= CURRENT_UI_VERSION) return s
            return s.copy(
                accent = if (s.accent.equals(OLD_DEFAULT_ACCENT, ignoreCase = true)) DEFAULT_ACCENT else s.accent,
                // Untouched old layout → new layout. A customized one is kept, with Spotify first and the new widgets after it.
                homeWidgets = if (s.homeWidgets == OLD_DEFAULT_WIDGETS) DEFAULT_WIDGETS
                    else (listOf("spotify") + s.homeWidgets + DEFAULT_WIDGETS).filter { it in ALL_WIDGETS }.distinct(),
                uiVersion = CURRENT_UI_VERSION,
            )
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
        _state.value = stored?.let(AppSettings::migrate) ?: AppSettings(uiVersion = AppSettings.CURRENT_UI_VERSION)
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
