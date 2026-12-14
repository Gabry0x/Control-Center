package com.pcc.core.jarvis

/**
 * What Aurora is saying, as the phone's text-to-speech reports it: [text] is exactly the string given to the engine,
 * [wordStart]..[wordEnd] the word being pronounced now (from the engine's own progress events) and [revealed] how much
 * of the text has been spoken so far. [finished] once the voice has stopped (end, interruption, or replies not read
 * aloud: then the whole text is revealed at once).
 */
data class AuroraSpeech(
    val id: Int,
    val text: String,
    val wordStart: Int = 0,
    val wordEnd: Int = 0,
    val revealed: Int = 0,
    val finished: Boolean = false,
) {
    /** The engine reached the word at [start]..[end]: never goes backwards, stays inside the text. */
    fun at(start: Int, end: Int): AuroraSpeech {
        val s = start.coerceIn(0, text.length)
        val e = end.coerceIn(s, text.length)
        return copy(wordStart = s, wordEnd = e, revealed = maxOf(revealed, e))
    }

    /** Everything visible, nothing highlighted: the voice ended (or the engine gives no word progress). */
    fun complete(): AuroraSpeech = copy(revealed = text.length, wordStart = text.length, wordEnd = text.length, finished = true)

    /** Stopped mid-sentence (interrupted): what was said stays, the rest is not shown as said. */
    fun stopped(): AuroraSpeech = copy(wordStart = revealed, wordEnd = revealed, finished = true)

    /** Whole text visible, still speaking: for engines without word progress. */
    fun revealAll(): AuroraSpeech = copy(revealed = text.length)
}
