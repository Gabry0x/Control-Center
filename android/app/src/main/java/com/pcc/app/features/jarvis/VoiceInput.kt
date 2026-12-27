package com.pcc.app.features.jarvis

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.AudioFormat
import android.os.Build
import android.os.Bundle
import android.speech.RecognitionListener
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import androidx.core.content.ContextCompat
import com.pcc.core.jarvis.HeardRequest

/**
 * Aurora's ears: the phone's own speech recognizer, used by the app (no system dialog), so it can wait for
 * "Aurora, svegliati" and listen again for the reply to a question. Each [listen] is one utterance: the recognizer
 * stops by itself on silence and reports the text (or an error) once. All calls go on the main thread.
 *
 * Privacy: while waiting for the wake phrase ONLY the on-device recognizer is used (Android 12+ with Italian installed
 * offline), so what is said before "Aurora, svegliati" never leaves the phone. There is no fallback to the default
 * (online) recognizer: without the offline Italian the waiting stays off ([wakeOnDevice]) and the app says how to
 * download it. Only the request said after the wake phrase uses the default recognizer.
 */
class VoiceInput(context: Context) {
    /** Whether the phone can wait for "Aurora, svegliati" with on-device recognition only. */
    enum class OnDeviceWake { READY, NO_ITALIAN, UNSUPPORTED }

    private val app = context.applicationContext
    private var recognizer: SpeechRecognizer? = null
    private var recognizerOnDevice = false
    private var onDeviceUnavailable = false
    private var session = 0
    private var mic: SilentMic? = null
    /** Continuous sessions that ended at once, in a row: after a few this phone's recognizer doesn't take our audio. */
    private var quickEnds = 0
    /** When the recognizer heard the end of the last request (0 = not reported): to measure how long it took to give the text. */
    var endOfSpeechAt = 0L
        private set

    /** The microphone permission was asked once at the first start (not asked again on every launch). */
    var askedPermission: Boolean
        get() = prefs.getBoolean("asked_mic", false)
        set(v) { prefs.edit().putBoolean("asked_mic", v).apply() }
    private val prefs = app.getSharedPreferences("jarvis", Context.MODE_PRIVATE)

    /** "Aurora, svegliati" always listening (also in the background, see AuroraListenService). Stored on this phone, on by default. */
    var wakeWord: Boolean
        get() = prefs.getBoolean("wake_word", true)
        set(on) { prefs.edit().putBoolean("wake_word", on).apply() }

    fun hasPermission() = ContextCompat.checkSelfPermission(app, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
    fun isAvailable() = SpeechRecognizer.isRecognitionAvailable(app)

    /** Can the wake phrase be heard on the phone only? NO_ITALIAN after the on-device engine said Italian is missing. */
    fun wakeOnDevice(): OnDeviceWake = when {
        Build.VERSION.SDK_INT < 31 || !SpeechRecognizer.isOnDeviceRecognitionAvailable(app) -> OnDeviceWake.UNSUPPORTED
        onDeviceUnavailable -> OnDeviceWake.NO_ITALIAN
        else -> OnDeviceWake.READY
    }

    /** Tries the on-device engine again (the offline Italian may have been downloaded meanwhile). */
    fun recheckOnDevice() { onDeviceUnavailable = false }

    /**
     * Asks Android to download the offline Italian for the on-device recognizer (Android 13+, the system shows its own
     * download). False when the phone can't do it from the app: the user downloads it from the settings.
     */
    fun downloadItalian(): Boolean {
        if (Build.VERSION.SDK_INT < 33 || !SpeechRecognizer.isOnDeviceRecognitionAvailable(app)) return false
        return runCatching {
            val r = SpeechRecognizer.createOnDeviceSpeechRecognizer(app)
            try { r.triggerModelDownload(Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH).putExtra(RecognizerIntent.EXTRA_LANGUAGE, "it-IT")) }
            finally { r.destroy() }
            onDeviceUnavailable = false
        }.isSuccess
    }

    /**
     * Listens for one utterance. [onPartial] gets the text while the user speaks (request mode only); [onDone] gets the
     * recognizer's alternatives, best first, or the error code (a SpeechRecognizer.ERROR_* value), with the last partial
     * text, whether a voice was heard and how long it took (so a one-word request cut short isn't lost).
     */
    fun listen(wake: Boolean, onPartial: (String) -> Unit, onLevel: (Float) -> Unit = {}, onDone: (HeardRequest.Attempt) -> Unit) {
        cancel()
        // Waiting for the wake phrase never goes to the online recognizer: without the on-device one it doesn't listen.
        if (wake && wakeOnDevice() != OnDeviceWake.READY) {
            onDone(HeardRequest.Attempt(emptyList(), ERROR_LANGUAGE_UNAVAILABLE, null, false, 0L))
            return
        }
        val onDevice = wake
        val r = recognizer?.takeIf { recognizerOnDevice == onDevice } ?: run {
            recognizer?.destroy()
            (if (onDevice && Build.VERSION.SDK_INT >= 31) SpeechRecognizer.createOnDeviceSpeechRecognizer(app) else SpeechRecognizer.createSpeechRecognizer(app))
                .also { recognizer = it; recognizerOnDevice = onDevice }
        }
        val id = ++session
        var finished = false
        var partial: String? = null
        var spoke = false
        var speechAfter = -1L
        val startedAt = System.currentTimeMillis()
        fun finish(results: List<String>, error: Int?) {
            if (finished || id != session) return
            finished = true
            // The on-device engine can't do Italian on this phone (offline Italian not installed): stop waiting.
            if (onDevice && error != null && error in ON_DEVICE_UNSUPPORTED) { onDeviceUnavailable = true; destroyRecognizer() }
            onDone(HeardRequest.Attempt(results, error, partial, spoke, System.currentTimeMillis() - startedAt, speechAfter))
        }
        r.setRecognitionListener(object : RecognitionListener {
            override fun onResults(b: Bundle?) = finish(b?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION).orEmpty().filter { it.isNotBlank() }, null)
            override fun onError(error: Int) = finish(emptyList(), error)
            override fun onPartialResults(b: Bundle?) {
                if (id == session && !wake) b?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull()?.takeIf { it.isNotBlank() }
                    ?.let { partial = it; spoke = true; onPartial(it) }
            }
            override fun onReadyForSpeech(params: Bundle?) {}
            override fun onBeginningOfSpeech() {
                if (id != session) return
                spoke = true
                if (speechAfter < 0) speechAfter = System.currentTimeMillis() - startedAt
            }
            // The recognizer's own measure of the user's voice (about -2..10 dB): drives the hologram while listening.
            override fun onRmsChanged(rmsdB: Float) { if (id == session && !wake) onLevel(((rmsdB + 2f) / 12f).coerceIn(0f, 1f)) }
            override fun onBufferReceived(buffer: ByteArray?) {}
            override fun onEndOfSpeech() { if (id == session && !wake) endOfSpeechAt = System.currentTimeMillis() }
            override fun onEvent(eventType: Int, params: Bundle?) {}
        })
        val intent = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE, "it-IT")
            .putExtra(RecognizerIntent.EXTRA_CALLING_PACKAGE, app.packageName)
            .putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 5)
            .putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, !wake)
        if (wake) intent.putExtra(RecognizerIntent.EXTRA_PREFER_OFFLINE, true) // on-device anyway: never sent to a server
        // A request ends after a shorter pause than the default (recognizers that support it): the answer starts sooner.
        else intent.putExtra(RecognizerIntent.EXTRA_SPEECH_INPUT_COMPLETE_SILENCE_LENGTH_MILLIS, 900L)
            .putExtra(RecognizerIntent.EXTRA_SPEECH_INPUT_POSSIBLY_COMPLETE_SILENCE_LENGTH_MILLIS, 700L)
        endOfSpeechAt = 0L
        try { r.startListening(intent) } catch (e: RuntimeException) { finish(emptyList(), SpeechRecognizer.ERROR_CLIENT) }
    }

    /** Waiting without start/stop sounds is possible: Android 13+, on-device recognizer, not yet refused by it. */
    fun silentWaiting(): Boolean = Build.VERSION.SDK_INT >= 33 && quickEnds < 3 && wakeOnDevice() == OnDeviceWake.READY

    /**
     * Waits with one long on-device session fed by [SilentMic], so nothing beeps. [onText] gets what was heard, piece by
     * piece ([final] = a whole utterance, otherwise while it is being said); [onEnd] runs if the session ends by itself
     * (error code or null). False when it can't be done on this phone: nothing was started.
     */
    fun listenContinuously(onText: (texts: List<String>, final: Boolean) -> Unit, onEnd: (Int?) -> Unit): Boolean {
        cancel()
        if (Build.VERSION.SDK_INT < 33 || !silentWaiting() || !hasPermission()) return false
        val source = SilentMic.open() ?: return false
        val r = recognizer?.takeIf { recognizerOnDevice } ?: run {
            recognizer?.destroy()
            SpeechRecognizer.createOnDeviceSpeechRecognizer(app).also { recognizer = it; recognizerOnDevice = true }
        }
        mic = source
        val id = session
        val startedAt = System.currentTimeMillis()
        var heardSomething = false
        fun deliver(b: Bundle?, final: Boolean) {
            if (id != session) return
            val texts = b?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION).orEmpty().filter { it.isNotBlank() }
            if (texts.isEmpty()) return
            heardSomething = true
            quickEnds = 0
            onText(texts, final)
        }
        fun end(error: Int?) {
            if (id != session) return
            session++
            closeMic()
            if (error != null && error in ON_DEVICE_UNSUPPORTED) { onDeviceUnavailable = true; destroyRecognizer() }
            else if (!heardSomething && System.currentTimeMillis() - startedAt < 2_500) quickEnds++
            else quickEnds = 0
            onEnd(error)
        }
        r.setRecognitionListener(object : RecognitionListener {
            override fun onPartialResults(b: Bundle?) = deliver(b, final = false)
            override fun onSegmentResults(segmentResults: Bundle) = deliver(segmentResults, final = true)
            override fun onEndOfSegmentedSession() = end(null)
            override fun onResults(b: Bundle?) { deliver(b, final = true); end(null) }
            override fun onError(error: Int) = end(error)
            override fun onReadyForSpeech(params: Bundle?) {}
            override fun onBeginningOfSpeech() {}
            override fun onRmsChanged(rmsdB: Float) {}
            override fun onBufferReceived(buffer: ByteArray?) {}
            override fun onEndOfSpeech() {}
            override fun onEvent(eventType: Int, params: Bundle?) {}
        })
        val intent = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE, "it-IT")
            .putExtra(RecognizerIntent.EXTRA_CALLING_PACKAGE, app.packageName)
            .putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, true)
            .putExtra(RecognizerIntent.EXTRA_PREFER_OFFLINE, true)
            .putExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE, source.source)
            .putExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE_CHANNEL_COUNT, 1)
            .putExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE_ENCODING, AudioFormat.ENCODING_PCM_16BIT)
            .putExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE_SAMPLING_RATE, SilentMic.RATE)
            .putExtra(RecognizerIntent.EXTRA_SEGMENTED_SESSION, RecognizerIntent.EXTRA_AUDIO_SOURCE)
        try { r.startListening(intent) } catch (e: RuntimeException) { end(SpeechRecognizer.ERROR_CLIENT) }
        return true
    }

    private fun closeMic() { mic?.close(); mic = null }

    /** Stops the current listening without a result. */
    fun cancel() {
        session++
        closeMic()
        recognizer?.cancel()
    }

    /** Releases the recognizer (it's created again on the next [listen]), e.g. after it got stuck. */
    fun destroyRecognizer() {
        session++
        closeMic()
        recognizer?.destroy()
        recognizer = null
    }

    companion object {
        /** SpeechRecognizer.ERROR_LANGUAGE_UNAVAILABLE (Android 12+). */
        const val ERROR_LANGUAGE_UNAVAILABLE = 13
        // ERROR_LANGUAGE_NOT_SUPPORTED (12) and ERROR_LANGUAGE_UNAVAILABLE (13), Android 12+.
        val ON_DEVICE_UNSUPPORTED = setOf(12, 13)
    }
}
