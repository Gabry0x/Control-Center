package com.pcc.app.features.jarvis

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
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
 * For the wake phrase the on-device recognizer is preferred where the phone has one (Android 12+), so the waiting audio
 * stays on the phone; it falls back to the default recognizer when Italian isn't installed on the device.
 */
class VoiceInput(context: Context) {
    private val app = context.applicationContext
    private var recognizer: SpeechRecognizer? = null
    private var recognizerOnDevice = false
    private var onDeviceUnavailable = false
    private var session = 0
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

    /**
     * Listens for one utterance. [onPartial] gets the text while the user speaks (request mode only); [onDone] gets the
     * recognizer's alternatives, best first, or the error code (a SpeechRecognizer.ERROR_* value), with the last partial
     * text, whether a voice was heard and how long it took (so a one-word request cut short isn't lost).
     */
    fun listen(wake: Boolean, onPartial: (String) -> Unit, onLevel: (Float) -> Unit = {}, onDone: (HeardRequest.Attempt) -> Unit) {
        cancel()
        val onDevice = wake && !onDeviceUnavailable && Build.VERSION.SDK_INT >= 31 && SpeechRecognizer.isOnDeviceRecognitionAvailable(app)
        val r = recognizer?.takeIf { recognizerOnDevice == onDevice } ?: run {
            recognizer?.destroy()
            (if (onDevice && Build.VERSION.SDK_INT >= 31) SpeechRecognizer.createOnDeviceSpeechRecognizer(app) else SpeechRecognizer.createSpeechRecognizer(app))
                .also { recognizer = it; recognizerOnDevice = onDevice }
        }
        val id = ++session
        var finished = false
        var partial: String? = null
        var spoke = false
        val startedAt = System.currentTimeMillis()
        fun finish(results: List<String>, error: Int?) {
            if (finished || id != session) return
            finished = true
            // The on-device engine can't do Italian on this phone: use the default recognizer from now on.
            if (onDevice && error != null && error in ON_DEVICE_UNSUPPORTED) { onDeviceUnavailable = true; destroyRecognizer() }
            onDone(HeardRequest.Attempt(results, error, partial, spoke, System.currentTimeMillis() - startedAt))
        }
        r.setRecognitionListener(object : RecognitionListener {
            override fun onResults(b: Bundle?) = finish(b?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION).orEmpty().filter { it.isNotBlank() }, null)
            override fun onError(error: Int) = finish(emptyList(), error)
            override fun onPartialResults(b: Bundle?) {
                if (id == session && !wake) b?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull()?.takeIf { it.isNotBlank() }
                    ?.let { partial = it; spoke = true; onPartial(it) }
            }
            override fun onReadyForSpeech(params: Bundle?) {}
            override fun onBeginningOfSpeech() { if (id == session) spoke = true }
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
        if (wake) intent.putExtra(RecognizerIntent.EXTRA_PREFER_OFFLINE, true)
        // A request ends after a shorter pause than the default (recognizers that support it): the answer starts sooner.
        else intent.putExtra(RecognizerIntent.EXTRA_SPEECH_INPUT_COMPLETE_SILENCE_LENGTH_MILLIS, 900L)
            .putExtra(RecognizerIntent.EXTRA_SPEECH_INPUT_POSSIBLY_COMPLETE_SILENCE_LENGTH_MILLIS, 700L)
        endOfSpeechAt = 0L
        try { r.startListening(intent) } catch (e: RuntimeException) { finish(emptyList(), SpeechRecognizer.ERROR_CLIENT) }
    }

    /** Stops the current listening without a result. */
    fun cancel() {
        session++
        recognizer?.cancel()
    }

    /** Releases the recognizer (it's created again on the next [listen]), e.g. after it got stuck. */
    fun destroyRecognizer() {
        session++
        recognizer?.destroy()
        recognizer = null
    }

    private companion object {
        // ERROR_LANGUAGE_NOT_SUPPORTED (12) and ERROR_LANGUAGE_UNAVAILABLE (13), Android 12+.
        val ON_DEVICE_UNSUPPORTED = setOf(12, 13)
    }
}
