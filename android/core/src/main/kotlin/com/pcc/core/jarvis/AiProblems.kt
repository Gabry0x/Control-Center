package com.pcc.core.jarvis

import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull

/**
 * Lines for the diagnostics log from the "timing" of an Aurora answer (agent 2.9.8+): the real error of each AI endpoint
 * when nobody could answer ("Gemini errore 429: … · riserva FreeLLMAPI errore 502: …"), and why the backup answered
 * instead of the main AI. Empty when the main AI answered (or the agent is older).
 */
fun aiProblems(timing: JsonObject?): List<String> {
    fun s(key: String) = (timing?.get(key) as? JsonPrimitive)?.contentOrNull?.takeIf { it.isNotBlank() }
    return listOfNotNull(
        s("error")?.let { "✗ AI non riuscita: $it" },
        s("fallback")?.let { "↪ riserva: $it" },
    )
}
