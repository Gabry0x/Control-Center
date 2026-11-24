package com.pcc.core.ai

import com.pcc.core.engine.ActionEngine
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionJson
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionSource
import com.pcc.core.model.ActionStatus
import com.pcc.core.security.AiMode
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put

sealed interface AssistantEvent {
    data class Thinking(val round: Int) : AssistantEvent
    data class ToolStarted(val callId: String, val tool: String, val actionType: String?, val arguments: String) : AssistantEvent
    data class ToolFinished(val callId: String, val tool: String, val result: ActionResult) : AssistantEvent
    data class Reply(val text: String) : AssistantEvent
    data class Failed(val message: String) : AssistantEvent
}

interface ConversationStore {
    suspend fun load(): List<ChatMessage>
    suspend fun save(messages: List<ChatMessage>)
}

class InMemoryConversationStore : ConversationStore {
    var messages: List<ChatMessage> = emptyList()
    override suspend fun load() = messages
    override suspend fun save(messages: List<ChatMessage>) { this.messages = messages }
}

/**
 * Turns natural language into Action Engine calls. The model only sees tools generated from registered
 * action descriptors allowed by the AI policy; every call goes through [ActionEngine.execute] with
 * source = AI, so validation, permissions, confirmations and logging always apply.
 */
class AiAssistant(
    private val engine: ActionEngine,
    private val providerFactory: () -> AiProvider,
    private val store: ConversationStore = InMemoryConversationStore(),
    private val maxRounds: Int = 10,
    private val historyLimit: Int = 40,
) {
    private val _messages = MutableStateFlow<List<ChatMessage>>(emptyList())
    val messages: StateFlow<List<ChatMessage>> = _messages.asStateFlow()
    private val _events = MutableSharedFlow<AssistantEvent>(extraBufferCapacity = 64)
    val events: SharedFlow<AssistantEvent> = _events.asSharedFlow()

    suspend fun restore() { _messages.value = store.load() }

    suspend fun clear() { _messages.value = emptyList(); store.save(emptyList()) }

    /** The tools currently offered to the model (after policy filtering). */
    fun availableTools(): Map<String, Pair<ToolSpec, String>> =
        engine.descriptors()
            .filter { it.aiToolName != null && engine.policy.check(it, ActionSource.AI) == null }
            .associate { it.aiToolName!! to (ToolSchema.toolFor(it) to it.type) }

    fun systemPrompt(): String = buildString {
        appendLine("You are the assistant of PC Control Center, an app that controls the user's Windows PC from an Android phone.")
        appendLine("You act only through the provided tools. They are the complete list of what you can do; if no tool fits, say so and suggest what the user could configure. Never claim an action happened unless a tool result says it succeeded.")
        appendLine("PC data: report only values returned by tools. Clearly separate (1) measured values, (2) sensors reported as unavailable, (3) your own assumptions or typical thresholds. Never invent temperatures, usage figures or app names.")
        appendLine("Before creating buttons for applications, call list_applications to check that they are installed and use their exact names. Prefer create_dashboard for a whole section; it shows the user a preview and asks for confirmation.")
        appendLine("Critical operations (shutdown, restart, deletions, Git push) are confirmed by the user through the app: just call the tool, do not ask for confirmation in chat as well.")
        appendLine("If a tool is denied or cancelled, explain it and do not retry it in a different way.")
        if (engine.policy.mode == AiMode.ANALYZE_ONLY) appendLine("You are in ANALYZE-ONLY mode: you can read data and suggest actions, but not change anything.")
        appendLine("Reply in the user's language, concisely.")
    }

    suspend fun send(userText: String): String {
        val provider = try { providerFactory() } catch (e: Exception) {
            if (e is CancellationException) throw e
            _events.emit(AssistantEvent.Failed(e.message ?: "Provider not configured")); return e.message ?: ""
        }
        append(ChatMessage(Role.USER, userText))
        if (engine.policy.mode == AiMode.DISABLED) {
            return finish("The assistant is disabled in Settings → AI.")
        }
        try {
            for (round in 1..maxRounds) {
                _events.emit(AssistantEvent.Thinking(round))
                val tools = availableTools()
                val turn = provider.complete(systemPrompt(), trimmedHistory(), tools.values.map { it.first })
                append(ChatMessage(Role.ASSISTANT, turn.text, turn.toolCalls, provider = provider.type.name, raw = turn.raw))
                if (turn.toolCalls.isEmpty()) return finish(turn.text, alreadyAppended = true)
                for (call in turn.toolCalls) {
                    val mapped = tools[call.name]
                    _events.emit(AssistantEvent.ToolStarted(call.id, call.name, mapped?.second, call.arguments.toString()))
                    val result = if (mapped == null) {
                        ActionResult(ActionStatus.INVALID, "Unknown tool '${call.name}'. Use only the provided tools.")
                    } else {
                        engine.execute(ActionDefinition(type = mapped.second, name = mapped.first.name, parameters = call.arguments), ActionSource.AI)
                    }
                    _events.emit(AssistantEvent.ToolFinished(call.id, call.name, result))
                    append(ChatMessage(Role.TOOL, encodeResult(result), toolCallId = call.id, toolName = call.name, isError = !result.isSuccess))
                }
            }
            return finish("I stopped after $maxRounds steps without finishing. Please rephrase or split the request.")
        } catch (e: CancellationException) {
            append(ChatMessage(Role.ASSISTANT, "(stopped by the user)"))
            throw e
        } catch (e: Exception) {
            val msg = "AI provider error: ${e.message}"
            _events.emit(AssistantEvent.Failed(msg))
            return finish(msg)
        }
    }

    private suspend fun finish(text: String, alreadyAppended: Boolean = false): String {
        if (!alreadyAppended) append(ChatMessage(Role.ASSISTANT, text))
        _events.emit(AssistantEvent.Reply(text))
        return text
    }

    private suspend fun append(m: ChatMessage) {
        _messages.value = _messages.value + m
        store.save(_messages.value)
    }

    /** Keeps the last messages but never starts with orphan tool results. */
    private fun trimmedHistory(): List<ChatMessage> {
        val all = _messages.value
        if (all.size <= historyLimit) return all
        var start = all.size - historyLimit
        while (start < all.size && all[start].role != Role.USER) start++
        return all.subList(start, all.size)
    }

    companion object {
        fun encodeResult(r: ActionResult): String {
            val o = buildJsonObject {
                put("status", r.status.name.lowercase())
                put("message", r.message)
                r.data?.let { put("data", it) }
                if (r.errors.isNotEmpty()) put("errors", kotlinx.serialization.json.JsonArray(r.errors.map { kotlinx.serialization.json.JsonPrimitive(it) }))
                r.steps?.let { s -> put("steps", kotlinx.serialization.json.JsonArray(s.map { kotlinx.serialization.json.JsonPrimitive("${it.status.name.lowercase()}: ${it.message}") })) }
            }
            return o.toString().let { if (it.length > 12_000) it.take(12_000) + "…(truncated)" else it }
        }
    }
}
