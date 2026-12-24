package com.pcc.core.commands

import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionStatus
import com.pcc.core.net.HttpException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put

// ---- Wire models (shared/Protocol/api.md, "Ambienti / workspaces") --------------------------------------------

@Serializable
data class MonitorRef(val deviceName: String, val width: Int, val height: Int, val x: Int = 0, val y: Int = 0, val primary: Boolean = false)

@Serializable
enum class WindowShowState { @SerialName("normal") NORMAL, @SerialName("maximized") MAXIMIZED, @SerialName("minimized") MINIMIZED }

/** Where a window goes: monitor and frame as fractions (0-1) of its work area. */
@Serializable
data class WindowSpot(val monitor: MonitorRef, val x: Double, val y: Double, val width: Double, val height: Double, val state: WindowShowState = WindowShowState.NORMAL)

@Serializable
data class AmbienteApp(val application: String, val path: String? = null, val window: WindowSpot? = null)

@Serializable
data class Ambiente(
    val id: String = "",
    val name: String = "",
    val icon: String? = null,
    val apps: List<AmbienteApp> = emptyList(),
    val closeGroups: List<String> = emptyList(),
    val actions: List<ActionDefinition> = emptyList(),
    val updatedAt: String? = null,
)

@Serializable
data class PixelRect(val x: Int, val y: Int, val width: Int, val height: Int)

@Serializable
data class DisplayInfo(val number: Int, val deviceName: String, val primary: Boolean = false, val bounds: PixelRect, val workArea: PixelRect, val scale: Int = 100) {
    val ref: MonitorRef get() = MonitorRef(deviceName, bounds.width, bounds.height, bounds.x, bounds.y, primary)
    val label: String get() = "Monitor $number" + (if (primary) " · principale" else "") + " · ${bounds.width}×${bounds.height}"
}

/** The PC's ambienti as the app reaches them (AgentClient in the app, a fake in tests). */
interface AmbientiApi {
    suspend fun list(): List<Ambiente>
    suspend fun save(a: Ambiente): Ambiente
    suspend fun delete(id: String)
    suspend fun displays(): List<DisplayInfo>
    /** Runs one action on the PC (workspace.activate / workspace.capture) as the user. */
    suspend fun execute(action: ActionDefinition, confirmationToken: String? = null): ActionResult
}

/** Named spots, the same the PC understands for "metti VS Code a sinistra". */
enum class SpotPreset(val label: String, val x: Double, val y: Double, val w: Double, val h: Double, val state: WindowShowState = WindowShowState.NORMAL) {
    FULL("Schermo intero", 0.0, 0.0, 1.0, 1.0, WindowShowState.MAXIMIZED),
    LEFT("Metà sinistra", 0.0, 0.0, 0.5, 1.0),
    RIGHT("Metà destra", 0.5, 0.0, 0.5, 1.0),
    TOP("Metà sopra", 0.0, 0.0, 1.0, 0.5),
    BOTTOM("Metà sotto", 0.0, 0.5, 1.0, 0.5),
    TOP_LEFT("In alto a sinistra", 0.0, 0.0, 0.5, 0.5),
    TOP_RIGHT("In alto a destra", 0.5, 0.0, 0.5, 0.5),
    BOTTOM_LEFT("In basso a sinistra", 0.0, 0.5, 0.5, 0.5),
    BOTTOM_RIGHT("In basso a destra", 0.5, 0.5, 0.5, 0.5),
    MINIMIZED("Ridotta a icona", 0.0, 0.0, 1.0, 1.0, WindowShowState.MINIMIZED);

    fun on(monitor: DisplayInfo) = WindowSpot(monitor.ref, x, y, w, h, state)

    companion object {
        /** The preset a saved spot matches (within 3%), or null for a free position saved from the PC. */
        fun of(spot: WindowSpot): SpotPreset? = entries.firstOrNull {
            it.state == spot.state && (it.state != WindowShowState.NORMAL ||
                (kotlin.math.abs(it.x - spot.x) < .03 && kotlin.math.abs(it.y - spot.y) < .03 && kotlin.math.abs(it.w - spot.width) < .03 && kotlin.math.abs(it.h - spot.height) < .03))
        }
    }
}

/** "Monitor 2, metà sinistra" for a saved spot, using today's monitors when the saved one is found. */
fun describeSpot(spot: WindowSpot?, displays: List<DisplayInfo>): String {
    if (spot == null) return "Posizione libera"
    val monitor = displays.firstOrNull { it.deviceName == spot.monitor.deviceName }?.let { "Monitor ${it.number}" }
        ?: if (spot.monitor.primary) "Monitor principale" else "Altro monitor"
    val where = SpotPreset.of(spot)?.label?.replaceFirstChar { it.lowercase() } ?: "posizione salvata"
    return "$monitor, $where"
}

/** One step of an activation, as the PC reported it. */
data class AmbienteStep(val title: String, val ok: Boolean, val message: String)

data class AmbientiUiState(
    val list: List<Ambiente> = emptyList(),
    val displays: List<DisplayInfo> = emptyList(),
    val loaded: Boolean = false,
    val busy: Boolean = false,
    val error: String? = null,
    /** Being edited (new: empty id). */
    val editing: Ambiente? = null,
    val result: ActionResult? = null,
    val resultFor: String? = null,
    val confirm: String? = null,
)

/**
 * The Ambienti screens' logic. The PC keeps the ambienti and does all the work; the app lists them, edits them,
 * asks the PC to activate one and shows each step's real outcome (confirmation when the PC asks for it).
 */
class AmbientiController(private val api: () -> AmbientiApi?) {
    private val _state = MutableStateFlow(AmbientiUiState())
    val state: StateFlow<AmbientiUiState> = _state.asStateFlow()
    private inline fun <T> attempt(block: () -> T): Result<T> = request({ _state.update { it.copy(busy = false) } }, block)
    private var pending: Pair<ActionDefinition, String>? = null

    suspend fun load() {
        val a = api() ?: return fail("Collega un PC per usare gli ambienti")
        attempt { a.list() to attempt { a.displays() }.getOrDefault(emptyList()) }
            .onSuccess { (list, displays) -> _state.update { it.copy(list = list, displays = displays, loaded = true, error = null) } }
            .onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    fun edit(a: Ambiente?) = _state.update { it.copy(editing = a ?: Ambiente(), error = null) }
    fun update(a: Ambiente) = _state.update { it.copy(editing = a) }
    fun closeEditor() = _state.update { it.copy(editing = null, error = null) }
    fun dismissResult() = _state.update { it.copy(result = null, resultFor = null) }

    suspend fun save() {
        val e = _state.value.editing ?: return
        val a = api() ?: return fail("Collega un PC per usare gli ambienti")
        if (e.name.isBlank()) return fail("Dai un nome all'ambiente")
        if (e.apps.isEmpty() && e.actions.isEmpty()) return fail("Aggiungi almeno un'app")
        busy()
        attempt { a.save(e.copy(name = e.name.trim(), apps = e.apps.map { it.copy(application = it.application.trim(), path = it.path?.trim()?.ifBlank { null }) })) }
            .onSuccess { _state.update { it.copy(editing = null, busy = false) }; load() }
            .onFailure { e2 -> fail(if (e2 is HttpException && e2.status == 400) e2.message ?: "Dati non validi" else CommandCenterController.explain(e2)) }
    }

    suspend fun delete(id: String) {
        val a = api() ?: return
        busy()
        attempt { a.delete(id) }.onSuccess { _state.update { it.copy(editing = null, busy = false) }; load() }.onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    suspend fun activate(ambiente: Ambiente) =
        run(ActionDefinition(type = "workspace.activate", name = ambiente.name, parameters = buildJsonObject { put("workspace", ambiente.id) }), ambiente.name)

    /** Saves the windows open on the PC now as an ambiente with this name. */
    suspend fun capture(name: String) {
        if (name.isBlank()) return fail("Dai un nome all'ambiente")
        run(ActionDefinition(type = "workspace.capture", parameters = buildJsonObject { put("name", name.trim()) }), name.trim())
        if (_state.value.result?.isSuccess == true) load()
    }

    suspend fun confirm(approve: Boolean) {
        val p = pending
        pending = null
        _state.update { it.copy(confirm = null) }
        if (!approve || p == null) return fail("Annullato: non ho fatto niente")
        run(p.first, _state.value.resultFor ?: "", p.second)
    }

    private suspend fun run(action: ActionDefinition, label: String, token: String? = null) {
        val a = api() ?: return fail("Collega un PC per usare gli ambienti")
        busy()
        _state.update { it.copy(resultFor = label) }
        attempt { a.execute(action, token) }
            .onSuccess { r ->
                if (r.status == ActionStatus.CONFIRMATION_REQUIRED && r.confirmationToken != null) {
                    pending = action to r.confirmationToken
                    _state.update { it.copy(busy = false, confirm = r.message.ifBlank { "Confermi?" }) }
                } else _state.update { it.copy(busy = false, result = r) }
            }
            .onFailure { e -> fail(CommandCenterController.explain(e)) }
    }

    private fun busy() = _state.update { it.copy(busy = true, error = null) }
    private fun fail(message: String) = _state.update { it.copy(busy = false, error = message) }

    companion object {
        /** The steps the PC returned in the activation's data (title, ok, message). */
        fun steps(r: ActionResult): List<AmbienteStep> = ((r.data as? JsonObject)?.get("steps") as? JsonArray).orEmpty().mapNotNull { e ->
            val o = e as? JsonObject ?: return@mapNotNull null
            AmbienteStep(
                o["title"]?.jsonPrimitive?.contentOrNull ?: return@mapNotNull null,
                (o["ok"] as? JsonPrimitive)?.booleanOrNull ?: false,
                o["message"]?.jsonPrimitive?.contentOrNull ?: "",
            )
        }

        /** The volume and macro extra actions the editor offers (others made elsewhere are kept as they are). */
        fun volumeOf(a: Ambiente): Int? = a.actions.firstOrNull { it.type == "audio.set_volume" }?.parameters?.get("level")?.jsonPrimitive?.contentOrNull?.toDoubleOrNull()?.toInt()
        fun macroOf(a: Ambiente): String? = a.actions.firstOrNull { it.type == "macro.run" }?.parameters?.get("macro")?.jsonPrimitive?.contentOrNull

        fun withVolume(a: Ambiente, level: Int?): Ambiente {
            val rest = a.actions.filterNot { it.type == "audio.set_volume" }
            return a.copy(actions = if (level == null) rest else rest + ActionDefinition(type = "audio.set_volume", parameters = buildJsonObject { put("level", level.coerceIn(0, 100)) }))
        }

        fun withMacro(a: Ambiente, macro: String?): Ambiente {
            val rest = a.actions.filterNot { it.type == "macro.run" }
            return a.copy(actions = if (macro.isNullOrBlank()) rest else rest + ActionDefinition(type = "macro.run", parameters = buildJsonObject { put("macro", macro) }))
        }

        val GROUPS = listOf("gaming", "browser", "chat", "office")
    }
}
