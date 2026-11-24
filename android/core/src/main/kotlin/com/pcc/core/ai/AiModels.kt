package com.pcc.core.ai

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject

@Serializable
enum class Role { @SerialName("user") USER, @SerialName("assistant") ASSISTANT, @SerialName("tool") TOOL }

@Serializable
data class ToolCall(val id: String, val name: String, val arguments: JsonObject)

/**
 * Provider-neutral chat message. [raw] keeps the provider's original assistant content so it can be
 * replayed unchanged (required e.g. for Anthropic thinking blocks and Gemini thought signatures).
 */
@Serializable
data class ChatMessage(
    val role: Role,
    val text: String = "",
    val toolCalls: List<ToolCall> = emptyList(),
    val toolCallId: String? = null,
    val toolName: String? = null,
    val isError: Boolean = false,
    val provider: String? = null,
    val raw: JsonElement? = null,
    val timestamp: Long = System.currentTimeMillis(),
)

data class ToolSpec(val name: String, val description: String, val inputSchema: JsonObject)

data class AssistantTurn(val text: String, val toolCalls: List<ToolCall>, val stopReason: String?, val raw: JsonElement?)

@Serializable
enum class ProviderType(val label: String, val defaultBaseUrl: String, val defaultModel: String, val needsKey: Boolean) {
    @SerialName("openai") OPENAI("OpenAI", "https://api.openai.com", "gpt-5", true),
    @SerialName("anthropic") ANTHROPIC("Anthropic", "https://api.anthropic.com", "claude-opus-5-5", true),
    @SerialName("gemini") GEMINI("Google Gemini", "https://generativelanguage.googleapis.com", "gemini-3.8-flash", true),
    @SerialName("ollama") OLLAMA("Ollama (local)", "http://192.168.1.10:11434", "llama3.1", false),
}

/** Non-secret provider settings (exportable). The API key is passed separately from secure storage. */
@Serializable
data class AiSettings(
    val provider: ProviderType = ProviderType.ANTHROPIC,
    val model: String = provider.defaultModel,
    val baseUrl: String = provider.defaultBaseUrl,
    val maxTokens: Int = 8000,
    /** Optional sampling temperature for providers/models that accept it (never sent to Anthropic). */
    val temperature: Double? = null,
)

interface AiProvider {
    val type: ProviderType
    suspend fun complete(system: String, messages: List<ChatMessage>, tools: List<ToolSpec>): AssistantTurn
}

class AiProviderException(message: String) : Exception(message)
