package com.pcc.core.ai

import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpTransport
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import java.util.UUID

private val json = Json { ignoreUnknownKeys = true; explicitNulls = false }

private fun JsonObject.obj(k: String) = this[k] as? JsonObject
private fun JsonObject.arr(k: String) = this[k] as? JsonArray
private fun JsonObject.s(k: String) = (this[k] as? JsonPrimitive)?.contentOrNull

private suspend fun HttpTransport.postJson(url: String, headers: Map<String, String>, body: JsonObject, timeoutMs: Long = 120_000): JsonObject {
    val res = send(HttpRequest("POST", url, headers + ("Content-Type" to "application/json"), body.toString(), timeoutMs))
    val parsed = runCatching { json.parseToJsonElement(res.body).jsonObject }.getOrNull()
    if (!res.isSuccess) {
        val err = parsed?.obj("error")
        val message = err?.s("message") ?: parsed?.s("error") ?: res.body.take(300)
        // 404 almost always means a retired or misspelled model id.
        val hint = if (res.status == 404) " — choose another model in Settings → AI (\"Load available models\")" else ""
        throw AiProviderException("HTTP ${res.status}: $message$hint")
    }
    return parsed ?: throw AiProviderException("Invalid JSON response")
}

private fun parseArgs(text: String?): JsonObject =
    text?.takeIf { it.isNotBlank() }?.let { runCatching { json.parseToJsonElement(it).jsonObject }.getOrNull() } ?: JsonObject(emptyMap())

fun createProvider(settings: AiSettings, apiKey: String?, http: HttpTransport): AiProvider {
    if (settings.provider.needsKey && apiKey.isNullOrBlank()) throw AiProviderException("Add an API key for ${settings.provider.label} in Settings")
    return when (settings.provider) {
        ProviderType.OPENAI -> OpenAiProvider(http, settings, apiKey!!)
        ProviderType.ANTHROPIC -> AnthropicProvider(http, settings, apiKey!!)
        ProviderType.GEMINI -> GeminiProvider(http, settings, apiKey!!)
        ProviderType.OLLAMA -> OllamaProvider(http, settings)
    }
}

/** OpenAI Chat Completions with function tools. */
class OpenAiProvider(private val http: HttpTransport, private val settings: AiSettings, private val apiKey: String) : AiProvider {
    override val type = ProviderType.OPENAI

    override suspend fun complete(system: String, messages: List<ChatMessage>, tools: List<ToolSpec>): AssistantTurn {
        val body = buildJsonObject {
            put("model", settings.model)
            put("messages", buildJsonArray {
                add(buildJsonObject { put("role", "system"); put("content", system) })
                messages.forEach { m -> add(encode(m)) }
            })
            if (tools.isNotEmpty()) put("tools", JsonArray(tools.map { t ->
                buildJsonObject { put("type", "function"); put("function", buildJsonObject { put("name", t.name); put("description", t.description); put("parameters", t.inputSchema) }) }
            }))
            put("max_completion_tokens", settings.maxTokens)
            settings.temperature?.let { put("temperature", it) }
        }
        val res = http.postJson(settings.baseUrl.trimEnd('/') + "/v1/chat/completions", mapOf("Authorization" to "Bearer $apiKey"), body)
        val choice = res.arr("choices")?.firstOrNull()?.jsonObject ?: throw AiProviderException("No choices in response")
        val msg = choice.obj("message") ?: JsonObject(emptyMap())
        val calls = msg.arr("tool_calls").orEmpty().map { it.jsonObject }.map { c ->
            val f = c.obj("function")!!
            ToolCall(c.s("id") ?: UUID.randomUUID().toString(), f.s("name") ?: "", parseArgs(f.s("arguments")))
        }
        return AssistantTurn(msg.s("content").orEmpty(), calls, choice.s("finish_reason"), msg)
    }

    private fun encode(m: ChatMessage): JsonObject = when (m.role) {
        Role.USER -> buildJsonObject { put("role", "user"); put("content", m.text) }
        Role.ASSISTANT -> if (m.provider == type.name && m.raw is JsonObject) m.raw else buildJsonObject {
            put("role", "assistant"); put("content", m.text)
            if (m.toolCalls.isNotEmpty()) put("tool_calls", JsonArray(m.toolCalls.map { c ->
                buildJsonObject { put("id", c.id); put("type", "function"); put("function", buildJsonObject { put("name", c.name); put("arguments", c.arguments.toString()) }) }
            }))
        }
        Role.TOOL -> buildJsonObject { put("role", "tool"); put("tool_call_id", m.toolCallId ?: ""); put("content", m.text) }
    }
}

/**
 * Anthropic Messages API (raw HTTP; the core is provider-neutral and has no SDK dependency).
 * Assistant content blocks are replayed unchanged so thinking blocks stay valid across tool rounds.
 */
class AnthropicProvider(private val http: HttpTransport, private val settings: AiSettings, private val apiKey: String) : AiProvider {
    override val type = ProviderType.ANTHROPIC

    private val isFirstParty get() = settings.baseUrl.contains("api.anthropic.com")
    private val supportsServerFallback get() = settings.model in setOf("claude-opus-5-5", "claude-fable-5-2", "claude-fable-5-1", "claude-opus-5", "claude-sonnet-5-5")

    override suspend fun complete(system: String, messages: List<ChatMessage>, tools: List<ToolSpec>): AssistantTurn {
        val useFallback = isFirstParty && supportsServerFallback
        val body = buildJsonObject {
            put("model", settings.model)
            put("max_tokens", settings.maxTokens)
            put("system", system)
            put("messages", JsonArray(encodeMessages(messages)))
            if (tools.isNotEmpty()) put("tools", JsonArray(tools.map { t ->
                buildJsonObject { put("name", t.name); put("description", t.description); put("input_schema", t.inputSchema) }
            }))
            // Server-side refusal fallback: on a policy decline the API re-runs the request on a fallback model.
            if (useFallback) put("fallbacks", "default")
        }
        val headers = buildMap {
            put("x-api-key", apiKey)
            put("anthropic-version", "2026-10-21")
            if (useFallback) put("anthropic-beta", "server-side-fallback-2026-07-01")
        }
        val res = http.postJson(settings.baseUrl.trimEnd('/') + "/v1/messages", headers, body, timeoutMs = 300_000)
        val stop = res.s("stop_reason")
        val content = res.arr("content") ?: JsonArray(emptyList())
        if (stop == "refusal") {
            val reason = res.obj("stop_details")?.s("explanation")
            return AssistantTurn("The model declined this request" + (reason?.let { ": $it" } ?: "."), emptyList(), stop, content)
        }
        val text = content.mapNotNull { (it as? JsonObject)?.takeIf { b -> b.s("type") == "text" }?.s("text") }.joinToString("\n")
        val calls = content.mapNotNull { it as? JsonObject }.filter { it.s("type") == "tool_use" }
            .map { ToolCall(it.s("id")!!, it.s("name")!!, it.obj("input") ?: JsonObject(emptyMap())) }
        return AssistantTurn(text, calls, stop, content)
    }

    /** Groups consecutive tool results into one user message (required for parallel tool use). */
    private fun encodeMessages(messages: List<ChatMessage>): List<JsonObject> {
        val out = mutableListOf<JsonObject>()
        var pendingResults = mutableListOf<JsonObject>()
        fun flush() {
            if (pendingResults.isNotEmpty()) { out += buildJsonObject { put("role", "user"); put("content", JsonArray(pendingResults)) }; pendingResults = mutableListOf() }
        }
        for (m in messages) when (m.role) {
            Role.TOOL -> pendingResults += buildJsonObject {
                put("type", "tool_result"); put("tool_use_id", m.toolCallId ?: ""); put("content", m.text); if (m.isError) put("is_error", true)
            }
            Role.USER -> { flush(); out += buildJsonObject { put("role", "user"); put("content", m.text) } }
            Role.ASSISTANT -> {
                flush()
                val content = if (m.provider == type.name && m.raw is JsonArray) m.raw else buildJsonArray {
                    if (m.text.isNotBlank()) add(buildJsonObject { put("type", "text"); put("text", m.text) })
                    m.toolCalls.forEach { c -> add(buildJsonObject { put("type", "tool_use"); put("id", c.id); put("name", c.name); put("input", c.arguments) }) }
                }
                out += buildJsonObject { put("role", "assistant"); put("content", content) }
            }
        }
        flush()
        return out
    }
}

/** Google Gemini generateContent with function declarations. */
class GeminiProvider(private val http: HttpTransport, private val settings: AiSettings, private val apiKey: String) : AiProvider {
    override val type = ProviderType.GEMINI

    override suspend fun complete(system: String, messages: List<ChatMessage>, tools: List<ToolSpec>): AssistantTurn {
        val body = buildJsonObject {
            put("systemInstruction", buildJsonObject { put("parts", buildJsonArray { add(buildJsonObject { put("text", system) }) }) })
            put("contents", JsonArray(encode(messages)))
            if (tools.isNotEmpty()) put("tools", buildJsonArray {
                add(buildJsonObject { put("functionDeclarations", JsonArray(tools.map { t ->
                    buildJsonObject { put("name", t.name); put("description", t.description); put("parameters", sanitize(t.inputSchema)) }
                })) })
            })
            put("generationConfig", buildJsonObject { put("maxOutputTokens", settings.maxTokens); settings.temperature?.let { put("temperature", it) } })
        }
        val url = settings.baseUrl.trimEnd('/') + "/v1beta/models/${settings.model}:generateContent"
        val res = http.postJson(url, mapOf("x-goog-api-key" to apiKey), body)
        val cand = res.arr("candidates")?.firstOrNull()?.jsonObject ?: throw AiProviderException(res.obj("promptFeedback")?.s("blockReason")?.let { "Blocked: $it" } ?: "No candidates")
        val content = cand.obj("content") ?: buildJsonObject { put("role", "model"); put("parts", JsonArray(emptyList())) }
        val parts = content.arr("parts").orEmpty().map { it.jsonObject }
        val text = parts.mapNotNull { p -> p.s("text")?.takeIf { p["thought"] == null } }.joinToString("")
        val calls = parts.mapNotNull { it.obj("functionCall") }.map { fc ->
            ToolCall(fc.s("id") ?: UUID.randomUUID().toString(), fc.s("name") ?: "", fc.obj("args") ?: JsonObject(emptyMap()))
        }
        return AssistantTurn(text, calls, cand.s("finishReason"), content)
    }

    private fun encode(messages: List<ChatMessage>): List<JsonObject> {
        val out = mutableListOf<JsonObject>()
        var responses = mutableListOf<JsonObject>()
        fun flush() { if (responses.isNotEmpty()) { out += buildJsonObject { put("role", "user"); put("parts", JsonArray(responses)) }; responses = mutableListOf() } }
        for (m in messages) when (m.role) {
            Role.TOOL -> responses += buildJsonObject {
                put("functionResponse", buildJsonObject {
                    put("name", m.toolName ?: ""); put("response", buildJsonObject { put("result", m.text) })
                })
            }
            Role.USER -> { flush(); out += buildJsonObject { put("role", "user"); put("parts", buildJsonArray { add(buildJsonObject { put("text", m.text) }) }) } }
            Role.ASSISTANT -> {
                flush()
                out += if (m.provider == type.name && m.raw is JsonObject) m.raw else buildJsonObject {
                    put("role", "model")
                    put("parts", buildJsonArray {
                        if (m.text.isNotBlank()) add(buildJsonObject { put("text", m.text) })
                        m.toolCalls.forEach { c -> add(buildJsonObject { put("functionCall", buildJsonObject { put("name", c.name); put("args", c.arguments) }) }) }
                    })
                }
            }
        }
        flush()
        return out
    }

    /** Gemini accepts an OpenAPI subset: drop keywords it rejects. */
    private fun sanitize(e: JsonElement): JsonElement = when (e) {
        is JsonObject -> JsonObject(e.filterKeys { it != "additionalProperties" && it != "format" }.mapValues { sanitize(it.value) })
        is JsonArray -> JsonArray(e.map(::sanitize))
        else -> e
    }
}

/** Ollama /api/chat — fully local, no data leaves the network. */
class OllamaProvider(private val http: HttpTransport, private val settings: AiSettings) : AiProvider {
    override val type = ProviderType.OLLAMA

    override suspend fun complete(system: String, messages: List<ChatMessage>, tools: List<ToolSpec>): AssistantTurn {
        val body = buildJsonObject {
            put("model", settings.model)
            put("stream", false)
            put("messages", buildJsonArray {
                add(buildJsonObject { put("role", "system"); put("content", system) })
                messages.forEach { m ->
                    add(when (m.role) {
                        Role.USER -> buildJsonObject { put("role", "user"); put("content", m.text) }
                        Role.ASSISTANT -> buildJsonObject {
                            put("role", "assistant"); put("content", m.text)
                            if (m.toolCalls.isNotEmpty()) put("tool_calls", JsonArray(m.toolCalls.map { c ->
                                buildJsonObject { put("function", buildJsonObject { put("name", c.name); put("arguments", c.arguments) }) }
                            }))
                        }
                        Role.TOOL -> buildJsonObject { put("role", "tool"); put("content", m.text); m.toolName?.let { put("tool_name", it) } }
                    })
                }
            })
            if (tools.isNotEmpty()) put("tools", JsonArray(tools.map { t ->
                buildJsonObject { put("type", "function"); put("function", buildJsonObject { put("name", t.name); put("description", t.description); put("parameters", t.inputSchema) }) }
            }))
            put("options", buildJsonObject { put("num_predict", settings.maxTokens); settings.temperature?.let { put("temperature", it) } })
        }
        val res = http.postJson(settings.baseUrl.trimEnd('/') + "/api/chat", emptyMap(), body, timeoutMs = 300_000)
        val msg = res.obj("message") ?: throw AiProviderException("Invalid Ollama response")
        val calls = msg.arr("tool_calls").orEmpty().map { it.jsonObject.obj("function")!! }.map { f ->
            val args = f["arguments"]
            ToolCall(UUID.randomUUID().toString(), f.s("name") ?: "", (args as? JsonObject) ?: parseArgs((args as? JsonPrimitive)?.contentOrNull))
        }
        return AssistantTurn(msg.s("content").orEmpty(), calls, res.s("done_reason"), msg)
    }
}
