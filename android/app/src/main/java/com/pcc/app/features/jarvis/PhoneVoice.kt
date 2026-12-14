package com.pcc.app.features.jarvis

import android.content.Context
import android.media.AudioManager
import android.media.audiofx.Visualizer
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import android.util.Log
import com.pcc.core.jarvis.AuroraSpeech
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.util.Locale
import kotlin.math.sqrt

/**
 * Aurora's voice lives on the phone: Android's own text-to-speech reads the answers (and the phone's speech
 * recognizer, see [VoiceInput], turns speech into the request). Nothing audio-related runs on the PC, so the
 * agent's RAM stays where it is. The engine is created on first use and released by [shutdown].
 *
 * For the hologram it also publishes, from the real playback:
 * - [speech]: the text being read and the word being pronounced, from the engine's own progress events
 *   (UtteranceProgressListener.onRangeStart). Engines that don't report words show the whole text when the voice starts.
 * - [level]: the loudness of Aurora's voice, measured on the audio actually played (a Visualizer on the speech's own
 *   audio session). Where Android refuses the Visualizer, each spoken word gives a short pulse instead.
 */
class PhoneVoice(context: Context) : TextToSpeech.OnInitListener {
    private val app = context.applicationContext
    private val prefs = app.getSharedPreferences("jarvis", Context.MODE_PRIVATE)
    private val _speakReplies = MutableStateFlow(prefs.getBoolean(KEY_SPEAK, true))
    /** Read Aurora's answers aloud. Stored on the phone. */
    val speakReplies: StateFlow<Boolean> = _speakReplies.asStateFlow()

    private var tts: TextToSpeech? = null
    private var ready = false
    private var pending: Pair<String, String>? = null
    private val main = Handler(Looper.getMainLooper())
    private var next = 0
    /** Called on the main thread when an utterance has been read to the end (not when it was stopped). */
    private val callbacks = mutableMapOf<String, () -> Unit>()
    private val _speaking = MutableStateFlow(false)
    /** True while the phone is reading an answer aloud (the wake word listener pauses meanwhile). */
    val speaking: StateFlow<Boolean> = _speaking.asStateFlow()

    private val _speech = MutableStateFlow<AuroraSpeech?>(null)
    /** The last answer and how far the voice got: shown under the hologram. */
    val speech: StateFlow<AuroraSpeech?> = _speech.asStateFlow()
    private val _level = MutableStateFlow(0f)
    /** Loudness of Aurora's voice now, 0..1. */
    val level: StateFlow<Float> = _level.asStateFlow()

    private val audioManager = app.getSystemService(AudioManager::class.java)
    private val session: Int = runCatching { audioManager.generateAudioSessionId() }.getOrDefault(AudioManager.ERROR)
    private var visualizer: Visualizer? = null
    private var measuredLevel = false

    fun setSpeakReplies(on: Boolean) {
        _speakReplies.value = on
        prefs.edit().putBoolean(KEY_SPEAK, on).apply()
        if (!on) stop()
    }

    /** Reads [text] aloud when replies are spoken; [onDone] runs once it's finished (right away when nothing is read). */
    fun speak(text: String, onDone: () -> Unit = {}) {
        if (text.isBlank()) { onDone(); return }
        val n = ++next
        if (!_speakReplies.value) { _speech.value = AuroraSpeech(n, text).complete(); onDone(); return }
        val id = "aurora-$n"
        callbacks.clear()
        callbacks[id] = onDone
        _speech.value = AuroraSpeech(n, text)
        _speaking.value = true
        val engine = tts ?: TextToSpeech(app, this).also { tts = it }
        if (ready) say(engine, text, id) else pending = id to text
    }

    private fun say(engine: TextToSpeech, text: String, id: String) {
        val params = Bundle()
        if (session != AudioManager.ERROR) params.putInt(TextToSpeech.Engine.KEY_PARAM_SESSION_ID, session)
        engine.speak(text, TextToSpeech.QUEUE_FLUSH, params, id)
    }

    override fun onInit(status: Int) {
        val engine = tts ?: return
        ready = status == TextToSpeech.SUCCESS
        if (!ready) { pending = null; engine.shutdown(); tts = null; finished(null, run = true); return }
        if (engine.setLanguage(Locale.ITALY) < TextToSpeech.LANG_AVAILABLE) engine.setLanguage(Locale.getDefault())
        engine.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
            override fun onStart(utteranceId: String?) { main.post { started(utteranceId) } }
            override fun onDone(utteranceId: String?) { main.post { finished(utteranceId, run = true) } }
            @Deprecated("Deprecated in Java") override fun onError(utteranceId: String?) { main.post { finished(utteranceId, run = true) } }
            override fun onStop(utteranceId: String?, interrupted: Boolean) { main.post { finished(utteranceId, run = false) } }
            override fun onRangeStart(utteranceId: String?, start: Int, end: Int, frame: Int) { main.post { word(utteranceId, start, end) } }
        })
        pending?.let { (id, text) -> pending = null; say(engine, text, id) }
    }

    private fun current(id: String?): AuroraSpeech? = _speech.value?.takeIf { id == "aurora-${it.id}" }

    private fun started(id: String?) {
        val s = current(id) ?: return
        startMeter()
        // No word progress from this engine within a moment: show the whole answer while it's read.
        main.postDelayed({ current(id)?.takeIf { it.revealed == 0 && !it.finished }?.let { _speech.value = it.revealAll() } }, 1200)
        _speech.value = s
    }

    private fun word(id: String?, start: Int, end: Int) {
        val s = current(id) ?: return
        _speech.value = s.at(start, end)
        if (!measuredLevel) pulse() // no real level available: each word gives a beat
    }

    /** [id] null means every pending utterance (the engine failed to start). */
    private fun finished(id: String?, run: Boolean) {
        val cb = if (id == null) callbacks.values.firstOrNull().also { callbacks.clear() } else callbacks.remove(id)
        _speech.value?.let { s -> if (id == null || id == "aurora-${s.id}") _speech.value = if (run) s.complete() else s.stopped() }
        // The callback goes first: it may start listening for a reply before "speaking" turns off and the wake
        // word listener would start in its place.
        if (run) cb?.invoke()
        if (callbacks.isEmpty()) { _speaking.value = false; stopMeter() }
    }

    fun stop() {
        pending = null; callbacks.clear(); _speaking.value = false; tts?.stop(); stopMeter()
        _speech.value?.let { if (!it.finished) _speech.value = it.stopped() }
    }

    fun shutdown() { stop(); tts?.shutdown(); tts = null; ready = false }

    // ------------------------------------------------------------------ voice level

    /** Measures the speech audio itself (its own session only, never the microphone or other apps). */
    private fun startMeter() {
        if (visualizer != null || session == AudioManager.ERROR) return
        visualizer = try {
            Visualizer(session).apply {
                captureSize = Visualizer.getCaptureSizeRange()[0].coerceAtLeast(128)
                setDataCaptureListener(object : Visualizer.OnDataCaptureListener {
                    override fun onWaveFormDataCapture(v: Visualizer?, wave: ByteArray?, rate: Int) {
                        if (wave == null || wave.isEmpty()) return
                        var sum = 0.0
                        for (b in wave) { val x = ((b.toInt() and 0xFF) - 128) / 128.0; sum += x * x }
                        val rms = sqrt(sum / wave.size).toFloat()
                        measuredLevel = true
                        _level.value = (rms * 3.2f).coerceIn(0f, 1f)
                    }
                    override fun onFftDataCapture(v: Visualizer?, fft: ByteArray?, rate: Int) {}
                }, Visualizer.getMaxCaptureRate(), true, false)
                enabled = true
            }
        } catch (e: RuntimeException) { // no permission or not supported on this phone: word pulses instead
            Log.i("Aurora", "Voice level not available: ${e.message}")
            null
        }
    }

    private fun stopMeter() {
        visualizer?.let { runCatching { it.enabled = false; it.release() } }
        visualizer = null
        measuredLevel = false
        _level.value = 0f
    }

    private fun pulse() {
        _level.value = 0.85f
        main.postDelayed({ if (!measuredLevel) _level.value = 0.35f }, 120)
    }

    private companion object { const val KEY_SPEAK = "speak_replies" }
}
