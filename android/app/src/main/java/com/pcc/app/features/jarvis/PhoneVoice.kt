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
        endStreamState()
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

    private fun say(engine: TextToSpeech, text: String, id: String, mode: Int = TextToSpeech.QUEUE_FLUSH) {
        val params = Bundle()
        if (session != AudioManager.ERROR) params.putInt(TextToSpeech.Engine.KEY_PARAM_SESSION_ID, session)
        engine.speak(text, mode, params, id)
    }

    // ------------------------------------------------------------------ streamed answers

    /** Speech id of the answer arriving sentence by sentence, -1 = none. */
    private var stream = -1
    private var streamParts = 0
    private var streamEnded = false
    private var streamDone: (() -> Unit)? = null
    /** Where each sentence starts in the whole answer, for the word highlight. */
    private val offsets = mutableMapOf<String, Int>()
    /** Sentences that arrived before the engine was ready. */
    private val queued = mutableListOf<Pair<String, String>>()
    /** When the voice last started (for the timings in the diagnostics log). */
    var lastStartedAt = 0L
        private set

    /**
     * Starts an answer that arrives sentence by sentence while the PC is still writing it: each [streamSentence] is
     * read as soon as it comes, so the voice starts with the first sentence. [endStream] gives the callback for the end.
     */
    fun beginStream() {
        stop()
        stream = ++next
        streamParts = 0
        _speech.value = AuroraSpeech(stream, "")
    }

    fun streamSentence(text: String) {
        val sentence = text.trim()
        if (stream < 0 || sentence.isEmpty()) return
        val s = _speech.value?.takeIf { it.id == stream } ?: AuroraSpeech(stream, "")
        val offset = if (s.text.isEmpty()) 0 else s.text.length + 1
        _speech.value = s.copy(text = if (s.text.isEmpty()) sentence else s.text + " " + sentence, finished = false)
        if (!_speakReplies.value) { _speech.value = _speech.value?.revealAll(); return }
        val id = "aurora-$stream-${streamParts++}"
        offsets[id] = offset
        callbacks[id] = {}
        _speaking.value = true
        val engine = tts ?: TextToSpeech(app, this).also { tts = it }
        if (ready) say(engine, sentence, id, TextToSpeech.QUEUE_ADD) else queued.add(id to sentence)
    }

    /** No more sentences: [onDone] runs when the last one has been read (at once if all were read already). */
    fun endStream(onDone: () -> Unit) {
        if (stream < 0) { onDone(); return }
        streamEnded = true
        streamDone = onDone
        if (callbacks.keys.none { it.startsWith("aurora-$stream-") }) finishStream(run = true)
    }

    private fun finishStream(run: Boolean) {
        val done = streamDone
        _speech.value?.takeIf { it.id == stream }?.let { _speech.value = if (run) it.complete() else it.stopped() }
        endStreamState()
        if (run) done?.invoke()
    }

    private fun endStreamState() {
        stream = -1; streamParts = 0; streamEnded = false; streamDone = null; offsets.clear(); queued.clear()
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
        queued.forEach { (id, text) -> say(engine, text, id, TextToSpeech.QUEUE_ADD) }
        queued.clear()
    }

    private fun current(id: String?): AuroraSpeech? =
        _speech.value?.takeIf { id == "aurora-${it.id}" || (id != null && id.startsWith("aurora-${it.id}-")) }

    private fun started(id: String?) {
        val s = current(id) ?: return
        lastStartedAt = System.currentTimeMillis()
        startMeter()
        // No word progress from this engine within a moment: show the whole answer while it's read.
        main.postDelayed({ current(id)?.takeIf { it.revealed == 0 && !it.finished }?.let { _speech.value = it.revealAll() } }, 1200)
        _speech.value = s
    }

    private fun word(id: String?, start: Int, end: Int) {
        val s = current(id) ?: return
        val offset = offsets[id] ?: 0
        _speech.value = s.at(start + offset, end + offset)
        if (!measuredLevel) pulse() // no real level available: each word gives a beat
    }

    /** [id] null means every pending utterance (the engine failed to start). */
    private fun finished(id: String?, run: Boolean) {
        if (stream >= 0 && (id == null || id.startsWith("aurora-$stream-"))) {
            // One sentence of a streamed answer: the answer ends with the last sentence after endStream.
            if (id == null) callbacks.clear() else { callbacks.remove(id); offsets.remove(id) }
            val left = callbacks.keys.any { it.startsWith("aurora-$stream-") }
            if (id == null || (!left && streamEnded)) finishStream(run = run || id == null)
            if (callbacks.isEmpty()) { _speaking.value = false; stopMeter() }
            return
        }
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
        endStreamState()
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
