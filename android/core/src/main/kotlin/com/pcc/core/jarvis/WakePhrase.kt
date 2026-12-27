package com.pcc.core.jarvis

import java.text.Normalizer

/**
 * Aurora's wake phrase, "Aurora, svegliati", matched on what the phone's speech recognizer heard. The recognizer is
 * not exact, so the match is lenient: the name (also "l'aurora") and any form of "svegliare" ("svegliati", "sveglia",
 * "svegliarti") close to each other, in either order. Whatever follows is the request itself, so
 * "Aurora svegliati, accendi la luce" wakes Aurora and sends "accendi la luce" straight away. The day's briefing
 * phrases also wake her with the name alone: "Aurora buongiorno", "Aurora, che abbiamo oggi?", "sono a casa Aurora".
 * So do the name by itself and the name at the start followed by an order or a question ("Aurora, accendi la luce").
 */
object WakePhrase {
    /** The phrase was heard; [request] is what was said after it (empty when only the phrase was said). */
    data class Match(val request: String)

    private const val MAX_GAP = 3

    /**
     * [custom]: the user's own phrases ("buonanotte"), already as [key]s. Said with the name before or after ("buonanotte
     * Aurora", "Aurora, buonanotte") they wake Aurora like the briefing phrases, and the phrase is the request.
     */
    fun match(heard: String, custom: Set<String> = emptySet()): Match? {
        val words = heard.split(Regex("\\s+")).filter { it.isNotBlank() }
        val norm = words.map(::normalize)
        for (i in norm.indices) {
            if (!isName(norm[i])) continue
            val wake = (maxOf(0, i - MAX_GAP)..minOf(norm.lastIndex, i + MAX_GAP)).firstOrNull { it != i && norm[it].startsWith("svegl") }
            if (wake != null) {
                val rest = words.drop(maxOf(i, wake) + 1).joinToString(" ").trim().trimStart(',', '.', '!', ':', ';', ' ')
                return Match(rest)
            }
            // "Aurora, buongiorno", "Aurora che abbiamo oggi?", "buongiorno Aurora", "sono a casa Aurora": the greeting is
            // the request itself (the day's briefing), so it wakes her with no "svegliati".
            val after = words.drop(i + 1)
            if (isBriefing(norm.drop(i + 1))) return Match(after.joinToString(" ").trim().trimStart(',', '.', '!', ':', ';', ' '))
            val before = norm.subList(0, i)
            if (i in 1..6 && isBriefing(before) && norm.size - i - 1 <= 1) return Match(words.take(i).joinToString(" ").trim().trimEnd(',', ' '))
            if (custom.isNotEmpty()) {
                if (joined(norm.drop(i + 1)) in custom) return Match(after.joinToString(" ").trim().trimStart(',', '.', '!', ':', ';', ' '))
                if (i >= 1 && norm.size - i - 1 == 0 && joined(dropFiller(before)) in custom) return Match(words.take(i).joinToString(" ").trim().trimEnd(',', ' '))
            }
        }
        // The name alone ("Aurora") or followed by an order or a question ("Aurora, accendi la luce"), only at the start.
        val first = norm.indexOfFirst { it.isNotEmpty() && it !in FILLER }
        if (first >= 0 && (norm[first] == "aurora" || norm[first] == "aurore")) {
            val rest = words.drop(first + 1).joinToString(" ").trim().trimStart(',', '.', '!', ':', ';', ' ')
            if (rest.isEmpty() || Conversation.soundsLikeRequest(rest)) return Match(rest)
        }
        return null
    }

    /** Any of the recognizer's alternatives with the wake phrase (the first one that has it). */
    fun matchAny(candidates: List<String>, custom: Set<String> = emptySet()): Match? = candidates.firstNotNullOfOrNull { match(it, custom) }

    /** A user's phrase as it is compared: lowercase words without accents or punctuation, without "ehi" and the name. */
    fun key(phrase: String): String {
        var w = phrase.split(Regex("[\\s,.;:!?]+")).map(::normalize).filter { it.isNotEmpty() }
        w = dropFiller(w)
        while (w.isNotEmpty() && isName(w.last())) w = w.dropLast(1)
        return w.joinToString(" ")
    }

    private fun dropFiller(words: List<String>): List<String> {
        var w = words.filter { it.isNotEmpty() }
        while (w.isNotEmpty() && (isName(w.first()) || w.first() in FILLER)) w = w.drop(1)
        return w
    }

    private val FILLER = setOf("ehi", "hey", "ok", "okay", "ciao", "senti")
    private fun joined(words: List<String>) = words.filter { it.isNotEmpty() }.joinToString(" ")

    /** True when Aurora's answer ends with a question, so the phone listens for the reply without another wake phrase. */
    fun asksQuestion(answer: String): Boolean = answer.trimEnd { it.isWhitespace() || it in "\"'»”)*_." && it != '?' }.endsWith("?")

    private val BRIEFING = Regex(
        "^(?:ciao )?(?:buongiorno|buon giorno|buondi)(?: a te)?$|" +
        "^(?:allora )?(?:che|cosa|che cosa) (?:abbiamo|ho|c e|ce|mi aspetta|si fa) (?:di bello )?oggi$|" +
        "^(?:come|come e|come sara) (?:la )?(?:mia )?giornata(?: di oggi)?$|^(?:fammi )?il (?:punto|riepilogo) (?:della giornata|di oggi)$|" +
        "^(?:sono|eccomi) (?:a casa|tornat[oa](?: a casa)?|rientrat[oa](?: a casa)?)$")

    /** The words (already normalized) are one of the phrases that ask for the day's briefing. */
    fun isBriefing(norm: List<String>): Boolean = norm.isNotEmpty() && BRIEFING.matches(norm.filter { it.isNotEmpty() }.joinToString(" "))

    private fun isName(w: String) = w == "aurora" || w == "laurora" || w == "aurore"

    internal fun normalizeWord(w: String): String = normalize(w)

    private fun normalize(w: String): String =
        Normalizer.normalize(w.lowercase(), Normalizer.Form.NFD).replace(Regex("\\p{M}+"), "").replace(Regex("[^a-z]"), "")
}
