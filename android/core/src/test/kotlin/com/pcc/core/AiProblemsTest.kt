package com.pcc.core

import com.pcc.core.jarvis.aiProblems
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class AiProblemsTest {
    private fun t(s: String) = Json.parseToJsonElement(s).jsonObject

    @Test fun `both endpoints failing are logged with their real errors`() {
        val lines = aiProblems(t("""{"totalMs":900,"error":"Gemini errore 429: You exceeded your current quota · riserva FreeLLMAPI errore 502: All 3 attempted provider key(s) failed authentication"}"""))
        assertEquals(1, lines.size)
        assertTrue(lines[0].contains("Gemini errore 429") && lines[0].contains("FreeLLMAPI errore 502"))
    }

    @Test fun `backup answering is logged with the reason`() {
        val lines = aiProblems(t("""{"endpoint":"backup","fallback":"Gemini errore 400: Request contains an invalid argument. → risposto da FreeLLMAPI"}"""))
        assertEquals(listOf("↪ riserva: Gemini errore 400: Request contains an invalid argument. → risposto da FreeLLMAPI"), lines)
    }

    @Test fun `nothing to log when the main ai answered or the agent is older`() {
        assertTrue(aiProblems(t("""{"endpoint":"primary","fallback":null,"error":null}""")).isEmpty())
        assertTrue(aiProblems(null).isEmpty())
    }
}
