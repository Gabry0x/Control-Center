package com.pcc.core.jarvis

/**
 * What to do when the phone's speech recognizer ends while Aurora listens for a request.
 *
 * A request of one word ("luce", "sì", "stop") is the hardest case for the recognizer: the utterance is so short that
 * it often ends with "no match" (or empty results) although the words were already shown as partial text, and right
 * after the wake phrase's recognizer is swapped for the request one the first start can fail at once (busy, client
 * error, an instant "no match"). Before this, any of those sent Aurora back to waiting for the wake phrase. Now:
 * - the last partial text is used when the final results are missing;
 * - one more listen is tried when the recognizer failed by itself or heard a voice it couldn't understand.
 */
object HeardRequest {
    // SpeechRecognizer.ERROR_* values (android.speech), repeated here so the logic is testable without Android.
    const val ERROR_NETWORK_TIMEOUT = 1
    const val ERROR_NETWORK = 2
    const val ERROR_AUDIO = 3
    const val ERROR_SERVER = 4
    const val ERROR_CLIENT = 5
    const val ERROR_SPEECH_TIMEOUT = 6
    const val ERROR_NO_MATCH = 7
    const val ERROR_RECOGNIZER_BUSY = 8
    const val ERROR_INSUFFICIENT_PERMISSIONS = 9
    const val ERROR_SERVER_DISCONNECTED = 11

    /** A "no match" this soon after the start, with no voice heard, is the recognizer failing, not the user's silence. */
    const val INSTANT_FAILURE_MS = 1_500L

    /** One listen for a request, as it ended. */
    data class Attempt(
        /** The recognizer's alternatives, best first. */
        val results: List<String>,
        /** The SpeechRecognizer.ERROR_* value, null when it gave results. */
        val error: Int?,
        /** The last partial text shown while the user spoke (null if none). */
        val partial: String? = null,
        /** The recognizer detected the start of speech (onBeginningOfSpeech) or a clear voice level. */
        val spoke: Boolean = false,
        /** Time from the start of listening to the end. */
        val elapsedMs: Long = 0,
        /** Time from the start of listening to the first voice heard, -1 = not reported. */
        val speechAfterMs: Long = -1,
    )

    sealed interface Outcome {
        /** Send this request. */
        data class Send(val text: String) : Outcome
        /** Listen once more; [fresh] = release the recognizer first, [notice] = what to tell the user (null = nothing). */
        data class Retry(val fresh: Boolean, val notice: String?) : Outcome
        /** Stop listening for a request (back to the wake phrase); [notice] = what to tell the user (null = nothing). */
        data class Stop(val notice: String?) : Outcome
    }

    const val NOT_UNDERSTOOD = "Non ho capito, ripeti"
    const val NO_MIC = "Serve il permesso del microfono"
    const val NO_SERVICE = "Riconoscimento vocale non raggiungibile, riprova"

    /** [retried] = this attempt is already the retry (only one per request, so a broken recognizer can't loop). */
    fun resolve(a: Attempt, retried: Boolean): Outcome {
        a.results.firstOrNull { it.isNotBlank() }?.let { return Outcome.Send(it.trim()) }
        val partial = a.partial?.trim()?.takeIf { it.isNotEmpty() }
        if (partial != null && (a.error == null || a.error == ERROR_NO_MATCH || a.error == ERROR_SPEECH_TIMEOUT)) return Outcome.Send(partial)
        return when (a.error) {
            ERROR_INSUFFICIENT_PERMISSIONS -> Outcome.Stop(NO_MIC)
            ERROR_NETWORK, ERROR_NETWORK_TIMEOUT, ERROR_SERVER, ERROR_SERVER_DISCONNECTED ->
                if (retried) Outcome.Stop(NO_SERVICE) else Outcome.Retry(fresh = true, notice = null)
            ERROR_CLIENT, ERROR_RECOGNIZER_BUSY, ERROR_AUDIO -> if (retried) Outcome.Stop(null) else Outcome.Retry(fresh = true, notice = null)
            ERROR_NO_MATCH, null -> when {
                retried -> Outcome.Stop(if (a.spoke) NOT_UNDERSTOOD else null)
                a.spoke -> Outcome.Retry(fresh = false, notice = NOT_UNDERSTOOD)
                a.elapsedMs < INSTANT_FAILURE_MS -> Outcome.Retry(fresh = true, notice = null)
                else -> Outcome.Stop(null)
            }
            ERROR_SPEECH_TIMEOUT -> if (a.spoke && !retried) Outcome.Retry(fresh = false, notice = NOT_UNDERSTOOD) else Outcome.Stop(null)
            else -> Outcome.Stop(null)
        }
    }
}
