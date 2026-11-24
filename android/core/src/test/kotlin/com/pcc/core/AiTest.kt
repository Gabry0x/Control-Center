package com.pcc.core

import com.pcc.core.ai.AiAssistant
import com.pcc.core.ai.AiSettings
import com.pcc.core.ai.ChatMessage
import com.pcc.core.ai.ProviderType
import com.pcc.core.ai.Role
import com.pcc.core.ai.ToolCall
import com.pcc.core.ai.ToolSpec
import com.pcc.core.ai.createProvider
import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import com.pcc.core.security.AiMode
import com.pcc.core.security.AiPolicy
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class ScriptedHttp(private vararg val bodies: String) : HttpTransport {
    val requests = mutableListOf<HttpRequest>()
    override suspend fun send(request: HttpRequest): HttpResponse {
        requests += request
        return HttpResponse(200, bodies.getOrElse(requests.size - 1) { bodies.last() })
    }
    fun body(i: Int) = Json.parseToJsonElement(requests[i].body!!).jsonObject
}

private fun anthropicToolUse(id: String, name: String, input: String) =
    """{"id":"m","type":"message","role":"assistant","stop_reason":"tool_use","content":[{"type":"thinking","thinking":"","signature":"sig"},{"type":"tool_use","id":"$id","name":"$name","input":$input}]}"""
private fun anthropicText(t: String) = """{"id":"m","type":"message","role":"assistant","stop_reason":"end_turn","content":[{"type":"text","text":"$t"}]}"""

class AiTest {
    private val settings = AiSettings(ProviderType.ANTHROPIC)

    @Test fun `dashboard builder flow - check apps, preview, confirm, save`() = runTest {
        val h = Harness(backgroundScope).init()
        h.engine.policy = AiPolicy(AiMode.AUTONOMOUS)
        val http = ScriptedHttp(
            anthropicToolUse("t1", "list_applications", "{}"),
            anthropicToolUse("t2", "create_dashboard", """{"name":"Università","icon":"school","buttons":[
                {"type":"application.launch","name":"MATLAB","icon":"calculate","parameters":{"application":"matlab"}},
                {"type":"application.launch","name":"LTspice","parameters":{"application":"ltspice"}},
                {"type":"application.launch","name":"KiCad","parameters":{"application":"kicad"}},
                {"type":"application.launch","name":"Chrome","parameters":{"application":"chrome"}}]}"""),
            anthropicText("Fatto: dashboard Università creata."),
        )
        val ai = AiAssistant(h.engine, { createProvider(settings, "test-key", http) })
        val reply = ai.send("Crea una dashboard università con MATLAB, LTspice, KiCad e Chrome")
        assertEquals("Fatto: dashboard Università creata.", reply)
        val section = h.repo.findSection("Università")!!
        assertEquals(listOf("MATLAB", "LTspice", "KiCad", "Chrome"), section.buttons.map { it.name })
        val confirmation = h.confirmer.requests.single()
        assertTrue(confirmation.preview!!.contains("MATLAB"))

        // Request format: headers, tools, thinking blocks replayed unchanged, tool results grouped.
        val req = http.requests[0]
        assertEquals("2026-10-21", req.headers["anthropic-version"])
        assertEquals("test-key", req.headers["x-api-key"])
        assertTrue(http.body(0)["tools"]!!.jsonArray.any { it.jsonObject["name"]!!.jsonPrimitive.content == "create_dashboard" })
        val second = http.body(1)["messages"]!!.jsonArray
        assertEquals("thinking", second[1].jsonObject["content"]!!.jsonArray[0].jsonObject["type"]!!.jsonPrimitive.content)
        assertEquals("tool_result", second[2].jsonObject["content"]!!.jsonArray[0].jsonObject["type"]!!.jsonPrimitive.content)
    }

    @Test fun `declined preview leaves the workspace untouched`() = runTest {
        val h = Harness(backgroundScope).init()
        h.confirmer.answer = false
        val http = ScriptedHttp(anthropicToolUse("t1", "create_dashboard_section", """{"name":"X"}"""), anthropicText("ok"))
        AiAssistant(h.engine, { createProvider(settings, "k", http) }).send("crea sezione X")
        assertTrue(h.repo.current.sections.isEmpty())
        assertTrue(http.body(1).toString().contains("Cancelled by the user"))
    }

    @Test fun `invented tools and invalid actions are rejected`() = runTest {
        val h = Harness(backgroundScope).init()
        h.engine.policy = AiPolicy(AiMode.AUTONOMOUS)
        val http = ScriptedHttp(
            anthropicToolUse("t1", "run_shell", """{"cmd":"format c:"}"""),
            anthropicToolUse("t2", "create_dashboard_button", """{"section":"none","name":"Bad","action":{"type":"shell.exec","parameters":{}}}"""),
            anthropicText("Non posso."),
        )
        AiAssistant(h.engine, { createProvider(settings, "k", http) }).send("formatta il disco")
        assertTrue(http.body(1).toString().contains("Unknown tool"))
        assertTrue(http.body(2).toString().contains("not available"))
        assertTrue(h.agent.executed.isEmpty())
    }

    @Test fun `analyze only mode exposes only read-only tools`() = runTest {
        val h = Harness(backgroundScope).init()
        h.engine.policy = AiPolicy(AiMode.ANALYZE_ONLY)
        val ai = AiAssistant(h.engine, { error("unused") })
        val tools = ai.availableTools().keys
        assertTrue("get_hardware_status" in tools && "list_dashboard" in tools)
        assertFalse("launch_application" in tools || "shutdown_pc" in tools || "create_dashboard" in tools)
    }

    @Test fun `refusal stop reason is surfaced`() = runTest {
        val h = Harness(backgroundScope).init()
        val http = ScriptedHttp("""{"stop_reason":"refusal","content":[],"stop_details":{"type":"refusal","category":"cyber","explanation":"policy"}}""")
        val reply = AiAssistant(h.engine, { createProvider(settings, "k", http) }).send("x")
        assertTrue(reply.startsWith("The model declined"))
        assertEquals("default", http.body(0)["fallbacks"]!!.jsonPrimitive.content)
    }

    private val history = listOf(
        ChatMessage(Role.USER, "Apri Discord e Spotify"),
        ChatMessage(Role.ASSISTANT, "", listOf(ToolCall("c1", "launch_application", JsonObject(mapOf("application" to kotlinx.serialization.json.JsonPrimitive("discord")))),
            ToolCall("c2", "launch_application", JsonObject(mapOf("application" to kotlinx.serialization.json.JsonPrimitive("spotify")))))),
        ChatMessage(Role.TOOL, "{\"status\":\"succeeded\"}", toolCallId = "c1", toolName = "launch_application"),
        ChatMessage(Role.TOOL, "{\"status\":\"succeeded\"}", toolCallId = "c2", toolName = "launch_application"),
    )
    private val tool = ToolSpec("launch_application", "Launch", Json.parseToJsonElement("""{"type":"object","properties":{"application":{"type":"string","format":"x"}},"additionalProperties":false}""").jsonObject)

    @Test fun `openai request and tool call parsing`() = runTest {
        val http = ScriptedHttp("""{"choices":[{"finish_reason":"tool_calls","message":{"role":"assistant","content":null,"tool_calls":[{"id":"x","type":"function","function":{"name":"set_system_volume","arguments":"{\"level\":30}"}}]}}]}""")
        val turn = createProvider(AiSettings(ProviderType.OPENAI, "gpt-5"), "k", http).complete("sys", history, listOf(tool))
        assertEquals(30, turn.toolCalls.single().arguments["level"]!!.jsonPrimitive.content.toInt())
        val msgs = http.body(0)["messages"]!!.jsonArray
        assertEquals("system", msgs[0].jsonObject["role"]!!.jsonPrimitive.content)
        assertEquals("tool", msgs[3].jsonObject["role"]!!.jsonPrimitive.content)
        assertEquals("Bearer k", http.requests[0].headers["Authorization"])
        assertTrue(http.requests[0].url.endsWith("/v1/chat/completions"))
    }

    @Test fun `gemini request groups function responses and strips unsupported schema keys`() = runTest {
        val http = ScriptedHttp("""{"candidates":[{"finishReason":"STOP","content":{"role":"model","parts":[{"functionCall":{"name":"spotify_play_pause","args":{}}}]}}]}""")
        val turn = createProvider(AiSettings(ProviderType.GEMINI, "gemini-2.5-flash"), "gk", http).complete("sys", history, listOf(tool))
        assertEquals("spotify_play_pause", turn.toolCalls.single().name)
        val body = http.body(0)
        assertFalse(body["tools"].toString().contains("additionalProperties"))
        assertEquals(2, body["contents"]!!.jsonArray[2].jsonObject["parts"]!!.jsonArray.size)
        assertEquals("gk", http.requests[0].headers["x-goog-api-key"])
    }

    @Test fun `ollama works without api key and parses object arguments`() = runTest {
        val http = ScriptedHttp("""{"done_reason":"stop","message":{"role":"assistant","content":"","tool_calls":[{"function":{"name":"get_hardware_status","arguments":{}}}]}}""")
        val turn = createProvider(AiSettings(ProviderType.OLLAMA, "llama3.1", "http://localhost:11434"), null, http).complete("sys", history, listOf(tool))
        assertEquals("get_hardware_status", turn.toolCalls.single().name)
        assertEquals("http://localhost:11434/api/chat", http.requests[0].url)
        assertFalse(http.requests[0].headers.containsKey("Authorization"))
    }
}
