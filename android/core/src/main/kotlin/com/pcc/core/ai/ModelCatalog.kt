package com.pcc.core.ai

import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpTransport
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonObject
import java.net.URLEncoder

/** A model offered by the provider: [id] goes in the Model field, [displayName] is what the provider calls it. */
data class ModelInfo(val id: String, val displayName: String = id)

/**
 * Lists the models the configured key can use, so the user picks a valid id instead of typing it
 * (providers retire model ids; a stale one fails with HTTP 404).
 */
object ModelCatalog {
    private val json = Json { ignoreUnknownKeys = true }

    suspend fun list(settings: AiSettings, apiKey: String?, http: HttpTransport): List<ModelInfo> {
        if (settings.provider.needsKey && apiKey.isNullOrBlank()) throw AiProviderException("Add an API key for ${settings.provider.label} first")
        val base = settings.baseUrl.trimEnd('/')
        return when (settings.provider) {
            ProviderType.GEMINI -> gemini(base, apiKey!!, http)
            ProviderType.OPENAI -> get(http, "$base/v1/models", mapOf("Authorization" to "Bearer $apiKey"))
                .arr("data").mapNotNull { it.s("id")?.let(::ModelInfo) }
            ProviderType.ANTHROPIC -> get(http, "$base/v1/models?limit=1000", mapOf("x-api-key" to apiKey!!, "anthropic-version" to "2023-06-01"))
                .arr("data").mapNotNull { m -> m.s("id")?.let { ModelInfo(it, m.s("display_name") ?: it) } }
            ProviderType.OLLAMA -> get(http, "$base/api/tags", emptyMap()).arr("models").mapNotNull { it.s("name")?.let(::ModelInfo) }
        }.distinctBy { it.id }.sortedBy { it.displayName.lowercase() }
    }

    /** Gemini: only models that support generateContent; ids come as "models/<id>". Follows pagination. */
    private suspend fun gemini(base: String, key: String, http: HttpTransport): List<ModelInfo> {
        val out = mutableListOf<ModelInfo>()
        var page: String? = null
        repeat(10) {
            val url = "$base/v1beta/models?pageSize=1000" + (page?.let { "&pageToken=" + URLEncoder.encode(it, "UTF-8") } ?: "")
            val res = get(http, url, mapOf("x-goog-api-key" to key))
            res.arr("models").forEach { m ->
                val methods = (m["supportedGenerationMethods"] as? JsonArray)?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }.orEmpty()
                val id = m.s("name")?.removePrefix("models/") ?: return@forEach
                if (methods.isEmpty() || "generateContent" in methods) out += ModelInfo(id, m.s("displayName") ?: id)
            }
            page = res.s("nextPageToken")?.ifBlank { null } ?: return out
        }
        return out
    }

    private suspend fun get(http: HttpTransport, url: String, headers: Map<String, String>): JsonObject {
        val res = http.send(HttpRequest("GET", url, headers, null, 20_000))
        val parsed = runCatching { json.parseToJsonElement(res.body).jsonObject }.getOrNull()
        if (!res.isSuccess) {
            val message = (parsed?.get("error") as? JsonObject)?.s("message") ?: parsed?.s("error") ?: res.body.take(200)
            throw AiProviderException("HTTP ${res.status}: $message")
        }
        return parsed ?: throw AiProviderException("Invalid JSON response")
    }

    private fun JsonObject.arr(k: String): List<JsonObject> = (this[k] as? JsonArray)?.mapNotNull { it as? JsonObject }.orEmpty()
    private fun JsonObject.s(k: String) = (this[k] as? JsonPrimitive)?.contentOrNull
}
