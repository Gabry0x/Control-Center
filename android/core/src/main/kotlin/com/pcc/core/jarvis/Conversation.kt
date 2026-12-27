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

    private fun words(text: String): List<String> = text.split(Regex("[^\\p{L}\\p{N}]+")).map(WakePhrase::normalizeWord).filter { it.isNotEmpty() }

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

    /** What was heard while she talks. */
    enum class Interrupt { NONE, STOP, NAME }

    /** "Basta" or "Aurora" said over her voice; a word she is saying herself doesn't count. */
    fun interrupt(heard: String, spoken: String): Interrupt {
        val own = words(spoken).toSet()
        val w = words(heard).toSet() - own
        return when {
            w.any { it in STOP } -> Interrupt.STOP
            "aurora" in w -> Interrupt.NAME
            else -> Interrupt.NONE
        }
    }
}
