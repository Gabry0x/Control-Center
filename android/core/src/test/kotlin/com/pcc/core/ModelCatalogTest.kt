package com.pcc.core

import com.pcc.core.ai.AiProviderException
import com.pcc.core.ai.AiSettings
import com.pcc.core.ai.ModelCatalog
import com.pcc.core.ai.ModelInfo
import com.pcc.core.ai.ProviderType
import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertTrue

class ModelCatalogTest {
    private class Pages(private vararg val responses: HttpResponse) : HttpTransport {
        val requests = mutableListOf<HttpRequest>()
        override suspend fun send(request: HttpRequest): HttpResponse { requests += request; return responses[requests.size - 1] }
    }

    @Test fun `gemini lists generateContent models across pages with their display names`() = runTest {
        val http = Pages(
            HttpResponse(200, """{"models":[
                {"name":"models/gemini-3.8-flash","displayName":"Gemini 3.8 Flash","supportedGenerationMethods":["generateContent","countTokens"]},
                {"name":"models/text-embedding-005","displayName":"Embedding","supportedGenerationMethods":["embedContent"]}],
                "nextPageToken":"p2"}"""),
            HttpResponse(200, """{"models":[{"name":"models/hydrogen-4","displayName":"Hydrogen 4","supportedGenerationMethods":["generateContent"]}]}"""),
        )
        val models = ModelCatalog.list(AiSettings(ProviderType.GEMINI), "key", http)
        assertEquals(listOf(ModelInfo("gemini-3.8-flash", "Gemini 3.8 Flash"), ModelInfo("hydrogen-4", "Hydrogen 4")), models)
        assertEquals("key", http.requests[0].headers["x-goog-api-key"])
        assertTrue(http.requests[1].url.endsWith("&pageToken=p2"))
        assertTrue(http.requests.none { "key" in it.url }, "the API key must not be put in the URL")
    }

    @Test fun `provider errors are reported`() = runTest {
        val http = Pages(HttpResponse(403, """{"error":{"message":"API key not valid"}}"""))
        val e = assertFailsWith<AiProviderException> { ModelCatalog.list(AiSettings(ProviderType.GEMINI), "bad", http) }
        assertEquals("HTTP 403: API key not valid", e.message)
    }

    @Test fun `a key is required for cloud providers`() = runTest {
        assertFailsWith<AiProviderException> { ModelCatalog.list(AiSettings(ProviderType.GEMINI), null, Pages()) }
    }

    @Test fun `ollama lists local models`() = runTest {
        val http = Pages(HttpResponse(200, """{"models":[{"name":"llama3.1:latest"},{"name":"qwen3:8b"}]}"""))
        assertEquals(listOf("llama3.1:latest", "qwen3:8b"), ModelCatalog.list(AiSettings(ProviderType.OLLAMA), null, http).map { it.id })
    }
}
