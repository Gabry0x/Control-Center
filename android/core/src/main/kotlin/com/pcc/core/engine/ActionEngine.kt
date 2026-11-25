package com.pcc.core.engine

import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionSource
import com.pcc.core.model.ActionStatus
import com.pcc.core.model.ActionTypeDescriptor
import com.pcc.core.model.Executor
import com.pcc.core.model.RiskLevel
import com.pcc.core.security.AiPolicy
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.serialization.json.JsonElement

/** Handler for an action executed inside the app (dashboard editing, macros, sequences, AI prompts). */
interface LocalActionHandler {
    val descriptor: ActionTypeDescriptor
    fun validate(action: ActionDefinition): List<String> = emptyList()
    fun risk(action: ActionDefinition, engine: ActionEngine): RiskLevel = descriptor.risk
    /** Optional human-readable preview shown in the confirmation dialog (e.g. a dashboard the AI wants to create). */
    fun preview(action: ActionDefinition): String? = null
    suspend fun execute(ctx: LocalContext): ActionResult
}

class LocalContext(val action: ActionDefinition, val source: ActionSource, val depth: Int, val confirmed: Boolean, val engine: ActionEngine) {
    suspend fun nested(step: ActionDefinition): ActionResult = engine.execute(step, source, depth + 1, confirmed)
}

/** Sends actions to the Windows agent. */
interface RemoteExecutor {
    suspend fun execute(action: ActionDefinition, source: ActionSource, confirmationToken: String?): ActionResult
    suspend fun descriptors(): List<ActionTypeDescriptor>
}

data class ConfirmationRequest(
    val action: ActionDefinition,
    val title: String,
    val message: String,
    val risk: RiskLevel,
    val source: ActionSource,
    val preview: String? = null,
)

fun interface Confirmer {
    suspend fun confirm(request: ConfirmationRequest): Boolean
}

data class ActionLogEntry(val timestamp: Long, val source: ActionSource, val type: String, val name: String?, val status: ActionStatus, val message: String, val depth: Int, val parameters: JsonElement)

interface ActionLog {
    fun record(entry: ActionLogEntry)
}

class InMemoryActionLog(private val capacity: Int = 500) : ActionLog {
    private val _entries = MutableStateFlow<List<ActionLogEntry>>(emptyList())
    val entries: StateFlow<List<ActionLogEntry>> = _entries.asStateFlow()
    override fun record(entry: ActionLogEntry) { _entries.value = (listOf(entry) + _entries.value).take(capacity) }
}

/**
 * Client-side Action Engine. Buttons, macros and the AI assistant all call [execute]; the engine
 * resolves the action type (local handler or agent module), validates parameters, applies the AI
 * policy, asks for confirmation and records the outcome. No UI code knows how an action is performed.
 */
class ActionEngine(
    private val remote: RemoteExecutor?,
    var confirmer: Confirmer,
    var policy: AiPolicy = AiPolicy(),
    private val log: ActionLog = InMemoryActionLog(),
    private val clock: () -> Long = System::currentTimeMillis,
) {
    private val local = linkedMapOf<String, LocalActionHandler>()
    private val _remoteDescriptors = MutableStateFlow<List<ActionTypeDescriptor>>(emptyList())
    val remoteDescriptors: StateFlow<List<ActionTypeDescriptor>> = _remoteDescriptors.asStateFlow()

    fun register(handler: LocalActionHandler) {
        require(handler.descriptor.executor == Executor.CLIENT) { "Local handlers must use executor=client" }
        local[handler.descriptor.type] = handler
    }

    fun registerAll(handlers: Iterable<LocalActionHandler>) = handlers.forEach(::register)

    /** Reloads the action types published by the agent's modules. Concurrent calls are serialized. */
    suspend fun refreshRemote(): Result<List<ActionTypeDescriptor>> = refreshLock.withLock { loadRemote() }

    private suspend fun loadRemote(): Result<List<ActionTypeDescriptor>> = runCatching {
        (remote ?: error("No PC paired")).descriptors().also { _remoteDescriptors.value = it }
    }.onFailure { if (it is CancellationException) throw it }
        .also { lastRemoteRefresh = clock() }

    private val refreshLock = kotlinx.coroutines.sync.Mutex()
    /** Time the last load of the PC's action types ended (successfully or not). */
    private var lastRemoteRefresh = Long.MIN_VALUE / 2

    /**
     * An action type that is not known yet may simply not have been loaded: the list is fetched when the app connects,
     * and if the PC was not reachable at that moment (agent starting, Wi-Fi reconnecting) it stayed empty while the
     * live connection recovered on its own — widgets then failed with "'sonar.status' is not available". Here a missing
     * type waits for a load already in progress (widgets start at the same moment as the reload on connection) or
     * triggers one, at most every 5 s while the list is not empty.
     */
    private suspend fun descriptorOrRefresh(type: String): ActionTypeDescriptor? {
        descriptor(type)?.let { return it }
        if (remote == null) return null
        val asked = clock()
        refreshLock.withLock {
            descriptor(type)?.let { return it }                       // a concurrent load just brought it
            if (lastRemoteRefresh >= asked) return null               // a load ended after we asked: really unknown
            if (_remoteDescriptors.value.isNotEmpty() && clock() - lastRemoteRefresh < 5_000) return null
            loadRemote()
        }
        return descriptor(type)
    }

    fun setRemoteDescriptors(list: List<ActionTypeDescriptor>) { _remoteDescriptors.value = list }

    /** Every action type currently usable — this is what the button builder and the AI tool list are generated from. */
    fun descriptors(): List<ActionTypeDescriptor> =
        (local.values.map { it.descriptor } + _remoteDescriptors.value.filter { it.type !in local }).sortedWith(compareBy({ it.category }, { it.title }))

    fun descriptor(type: String): ActionTypeDescriptor? = local[type]?.descriptor ?: _remoteDescriptors.value.firstOrNull { it.type == type }

    fun risk(action: ActionDefinition): RiskLevel = local[action.type]?.risk(action, this) ?: descriptor(action.type)?.risk ?: RiskLevel.SAFE

    suspend fun execute(action: ActionDefinition, source: ActionSource = ActionSource.USER, depth: Int = 0, confirmedByParent: Boolean = false): ActionResult {
        val result = try {
            run(action, source, depth, confirmedByParent)
        } catch (e: CancellationException) {
            throw e
        } catch (e: IllegalArgumentException) {
            ActionResult.fail(e.message ?: "Invalid request")
        } catch (e: Exception) {
            ActionResult.fail(e.message ?: e::class.simpleName ?: "Error")
        }
        log.record(ActionLogEntry(clock(), source, action.type, action.name, result.status, result.message, depth, action.parameters))
        return result
    }

    private suspend fun run(action: ActionDefinition, source: ActionSource, depth: Int, confirmedByParent: Boolean): ActionResult {
        if (depth > MAX_DEPTH) return ActionResult.denied("Maximum nesting depth ($MAX_DEPTH) exceeded")
        val d = descriptorOrRefresh(action.type)
            ?: return ActionResult.invalid(listOf("Action '${action.type}' is not available. Is the PC connected and the module enabled?"))

        val (params, errors) = ParameterValidator.validate(d, action.parameters)
        val normalized = action.copy(parameters = params)
        val handler = local[d.type]
        val allErrors = errors.ifEmpty { handler?.validate(normalized).orEmpty() }
        if (allErrors.isNotEmpty()) return ActionResult.invalid(allErrors)

        policy.check(d, source)?.let { return ActionResult.denied(it) }

        val risk = handler?.risk(normalized, this) ?: d.risk
        var confirmed = confirmedByParent
        if (!confirmed && policy.requiresConfirmation(risk, source, d)) {
            val ok = confirmer.confirm(ConfirmationRequest(normalized, normalized.name ?: d.title, confirmationText(d, risk, source), risk, source, handler?.preview(normalized)))
            if (!ok) return ActionResult.denied("Cancelled by the user")
            confirmed = true
        }

        if (handler != null) return handler.execute(LocalContext(normalized, source, depth, confirmed, this))

        val agent = remote ?: return ActionResult.fail("No PC paired")
        val first = agent.execute(normalized, source, null)
        if (first.status != ActionStatus.CONFIRMATION_REQUIRED) return first
        // The agent asks for its own confirmation (it enforces the same rules server-side).
        if (!confirmed) {
            val ok = confirmer.confirm(ConfirmationRequest(normalized, normalized.name ?: d.title, first.message, first.risk ?: risk, source, handler?.preview(normalized)))
            if (!ok) return ActionResult.denied("Cancelled by the user")
        }
        return agent.execute(normalized, source, first.confirmationToken)
    }

    private fun confirmationText(d: ActionTypeDescriptor, risk: RiskLevel, source: ActionSource): String {
        val who = if (source == ActionSource.AI) "The assistant wants to run" else "Run"
        val warning = when (risk) {
            RiskLevel.CRITICAL -> " This is a critical operation."
            RiskLevel.SENSITIVE -> " This changes something on your PC or workspace."
            RiskLevel.SAFE -> ""
        }
        return "$who \"${d.title}\"?$warning"
    }

    companion object { const val MAX_DEPTH = 8 }
}
