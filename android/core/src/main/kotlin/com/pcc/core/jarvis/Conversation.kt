package com.pcc.core.jarvis

/**
 * The open-microphone rules of a conversation with Aurora, decided on the phone: what closes it, what is only Aurora's own
 * voice coming back into the microphone, and what was plausibly said to her rather than to somebody else in the room.
 * The PC's AI gets the last word on the latter (a request heard this way is marked as a follow-up).
 */
object Conversation {
    /** How long Aurora keeps listening after an answer, when nobody starts speaking. */
    const val FOLLOW_UP_MS = 7_000L

    /** Words that stop her even while she talks, or in answer to her question. */
    private val STOP = setOf("basta", "stop", "fermati", "zitta", "silenzio", "smettila")
    private val CLOSING = setOf("grazie", "grazie mille", "ok grazie", "va bene grazie", "no grazie", "niente", "niente grazie", "a posto",
        "a posto cosi", "nient altro", "ok", "okay", "va bene", "perfetto", "perfetto grazie", "ciao", "chiudi")
    private val LEADING = setOf("e", "ed", "allora", "poi", "anche", "invece", "adesso", "ora", "oggi", "domani", "stasera", "stamattina",
        "per", "favore", "dai", "senti", "ehi", "hey", "ok", "okay", "mi")
    private val STARTERS = setOf(
        "accendi", "accendimi", "accendere", "spegni", "spegnimi", "spegnere", "apri", "aprimi", "chiudi", "metti", "mettimi", "togli", "alza", "abbassa",
        "imposta", "cerca", "cercami", "trova", "trovami", "fai", "fammi", "dimmi", "leggi", "leggimi", "ricordami", "ricorda", "segna", "salva",
        "aggiungi", "crea", "scrivi", "manda", "mandami", "mandamelo", "mandalo", "invia", "chiama", "riproduci", "suona", "pausa", "ferma", "stoppa",
        "continua", "riprendi", "avvia", "lancia", "blocca", "sospendi", "riavvia", "annulla", "mostra", "mostrami", "controlla", "organizza",
        "prepara", "traduci", "calcola", "spiega", "spiegami", "raccontami", "racconta", "consigliami", "aiutami", "dammi", "scansiona", "attiva",
        "disattiva", "silenzia", "aumenta", "diminuisci", "sposta", "cancella", "elimina", "rispondi", "ripeti", "voglio", "vorrei", "puoi", "potresti",
        "riesci", "che", "cosa", "quando", "quanto", "quanta", "quanti", "quante", "come", "dove", "chi", "quale", "quali", "qual", "perche",
        // "mi accendi la luce?", "mi dici che ore sono?"
        "accendi", "dici", "leggi", "spegni", "apri", "trovi", "cerchi", "spieghi", "mandi", "dai",
    )

    private fun words(text: String): List<String> = text.split(Regex("[^\\p{L}\\p{N}]+")).map(::word).filter { it.isNotEmpty() }

    /** One word as compared: lowercase, no accents; numbers as digits ("quindici" and "15" are the same word). */
    private fun word(raw: String): String =
        if (raw.any { it.isDigit() }) raw else WakePhrase.normalizeWord(raw).let { NUMBERS[it] ?: it }

    private val NUMBERS: Map<String, String> = buildMap {
        val units = listOf("zero", "uno", "due", "tre", "quattro", "cinque", "sei", "sette", "otto", "nove", "dieci", "undici", "dodici",
            "tredici", "quattordici", "quindici", "sedici", "diciassette", "diciotto", "diciannove")
        units.forEachIndexed { n, w -> put(w, n.toString()) }
        listOf("venti", "trenta", "quaranta", "cinquanta", "sessanta", "settanta", "ottanta", "novanta").forEachIndexed { i, ten ->
            val value = (i + 2) * 10
            put(ten, value.toString())
            for (u in 1..9) put(if (u == 1 || u == 8) ten.dropLast(1) + units[u] else ten + units[u], (value + u).toString())
        }
    }

    /** "Basta", "grazie", "ok Aurora basta": the conversation is over. After a question of hers only the stop words close it. */
    fun closes(heard: String, answeringQuestion: Boolean = false): Boolean {
        val w = words(heard).filterNot { it == "aurora" }
        if (w.isEmpty()) return false
        if (w.size <= 3 && w.any { it in STOP }) return true
        return !answeringQuestion && w.joinToString(" ") in CLOSING
    }

    /** True when [rest], said right after the name, sounds like an order or a question ("accendi la luce", "che ore sono"). */
    fun soundsLikeRequest(rest: String): Boolean {
        val w = words(rest)
        return w.dropWhile { it in LEADING && it !in STARTERS }.firstOrNull() in STARTERS
    }

    /**
     * Heard with the microphone left open: was it for Aurora? Her name, an order, a question or a few words
     * ("e domani?", "in cucina") yes; a longer sentence that is none of these is talk between people.
     */
    fun directedAtAurora(heard: String, custom: Set<String> = emptySet()): Boolean {
        val w = words(heard)
        if (w.isEmpty()) return false
        if (w.take(3).any { it == "aurora" } || WakePhrase.key(heard) in custom) return true
        return w.size <= 4 || soundsLikeRequest(heard)
    }

    /**
     * Aurora's own voice picked up by the microphone: most of the heard words are a stretch of what she has just said.
     * The microphone stays open, only that text is thrown away.
     */
    fun isEcho(heard: String, spoken: String): Boolean {
        val h = words(heard)
        val s = words(spoken)
        if (h.isEmpty() || s.isEmpty()) return false
        if (h.size == 1) return h[0] == s.last()
        val needed = (h.size * 7 + 9) / 10
        return s.indices.any { from ->
            // Longest common subsequence with a stretch of her words about as long as what was heard.
            val window = s.subList(from, minOf(s.size, from + h.size + 1))
            val row = IntArray(window.size + 1)
            for (word in h) {
                var diagonal = 0
                for (j in window.indices) {
                    val above = row[j + 1]
                    row[j + 1] = if (word == window[j]) diagonal + 1 else maxOf(above, row[j])
                    diagonal = above
                }
            }
            row[window.size] >= needed
        }
    }

    /** The microphone opens this long after her voice ends, so the last syllables in the room are not heard. */
    const val SETTLE_MS = 350L
    /** Her voice can only come back at the very start of a listen: words that begin later are the user's. */
    const val ECHO_WINDOW_MS = 1_200L

    /**
     * What the user said, without Aurora's own voice; null when it was only her. [spoken] is her answer as written;
     * it is compared also as pronounced ("15:00" → "quindici"). [speechAfterMs]: when the voice was first heard after
     * the microphone opened (negative = not known). A user repeating her words later ("il salotto") is not an echo.
     */
    fun withoutEcho(heard: String, spoken: String, speechAfterMs: Long): String? {
        if (speechAfterMs > ECHO_WINDOW_MS || spoken.isBlank()) return heard
        val forms = listOf(spoken, SpeechText.prepare(spoken).text).distinct()
        if (forms.any { isEcho(heard, it) }) return null
        // The end of her sentence followed by the user's words: only hers are cut off.
        val tokens = heard.split(Regex("\\s+")).filter { it.isNotBlank() }
        val cut = (tokens.size - 1 downTo 1).firstOrNull { n ->
            val start = words(tokens.take(n).joinToString(" "))
            start.size >= 2 && forms.any { words(it).takeLast(start.size) == start }
        } ?: return heard
        return tokens.drop(cut).joinToString(" ")
    }

    /** What was heard while she talks. */
    enum class Interrupt { NONE, STOP, NAME }

    /** The same word, or one letter changed, added or missing (only for words of 4 letters or more). */
    private fun almost(a: String, b: String): Boolean {
        if (a == b) return true
        if (minOf(a.length, b.length) < 4 || kotlin.math.abs(a.length - b.length) > 1) return false
        val head = a.commonPrefixWith(b).length
        val tail = a.substring(head).commonSuffixWith(b.substring(head)).length
        return maxOf(a.length, b.length) - head - tail <= 1
    }

    /** "Basta" or "Aurora" said over her voice; a word she is saying herself doesn't count. */
    fun interrupt(heard: String, spoken: String): Interrupt {
        val own = (words(spoken) + words(SpeechText.prepare(spoken).text)).toSet()
        // A word one letter away from one she is saying ("pasta" heard as "basta") is her voice too.
        val w = words(heard).filterNot { h -> own.any { almost(h, it) } }.toSet()
        return when {
            w.any { it in STOP } -> Interrupt.STOP
            "aurora" in w -> Interrupt.NAME
            else -> Interrupt.NONE
        }
    }
}
