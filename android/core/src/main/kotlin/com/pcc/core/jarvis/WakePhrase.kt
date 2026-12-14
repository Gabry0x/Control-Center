package com.pcc.core.jarvis

import java.text.Normalizer

/**
 * Aurora's wake phrase, "Aurora, svegliati", matched on what the phone's speech recognizer heard. The recognizer is
 * not exact, so the match is lenient: the name (also "l'aurora") and any form of "svegliare" ("svegliati", "sveglia",
 * "svegliarti") close to each other, in either order. Whatever follows is the request itself, so
 * "Aurora svegliati, accendi la luce" wakes Aurora and sends "accendi la luce" straight away.
 */
object WakePhrase {
    /** The phrase was heard; [request] is what was said after it (empty when only the phrase was said). */
    data class Match(val request: String)

    private const val MAX_GAP = 3

    fun match(heard: String): Match? {
        val words = heard.split(Regex("\\s+")).filter { it.isNotBlank() }
        val norm = words.map(::normalize)
        for (i in norm.indices) {
            if (!isName(norm[i])) continue
            val wake = (maxOf(0, i - MAX_GAP)..minOf(norm.lastIndex, i + MAX_GAP)).firstOrNull { it != i && norm[it].startsWith("svegl") } ?: continue
            val rest = words.drop(maxOf(i, wake) + 1).joinToString(" ").trim().trimStart(',', '.', '!', ':', ';', ' ')
            return Match(rest)
        }
        return null
    }

    /** Any of the recognizer's alternatives with the wake phrase (the first one that has it). */
    fun matchAny(candidates: List<String>): Match? = candidates.firstNotNullOfOrNull(::match)

    /** True when Aurora's answer ends with a question, so the phone listens for the reply without another wake phrase. */
    fun asksQuestion(answer: String): Boolean = answer.trimEnd { it.isWhitespace() || it in "\"'»”)*_." && it != '?' }.endsWith("?")

    private fun isName(w: String) = w == "aurora" || w == "laurora" || w == "aurore"

    private fun normalize(w: String): String =
        Normalizer.normalize(w.lowercase(), Normalizer.Form.NFD).replace(Regex("\\p{M}+"), "").replace(Regex("[^a-z]"), "")
}
