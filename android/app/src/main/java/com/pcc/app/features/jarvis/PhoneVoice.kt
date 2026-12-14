package com.pcc.app.features.jarvis

import android.content.Context
import android.os.Handler
import android.os.Looper
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.util.Locale

/**
 * Aurora's voice lives on the phone: Android's own text-to-speech reads the answers (and the phone's speech
 * recognizer, see [VoiceInput], turns speech into the request). Nothing audio-related runs on the PC, so the
 * agent's RAM stays where it is. The engine is created on first use and released by [shutdown].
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

    fun setSpeakReplies(on: Boolean) {
        _speakReplies.value = on
        prefs.edit().putBoolean(KEY_SPEAK, on).apply()
        if (!on) stop()
    }

    /** Reads [text] aloud when replies are spoken; [onDone] runs once it's finished (right away when nothing is read). */
    fun speak(text: String, onDone: () -> Unit = {}) {
        if (!_speakReplies.value || text.isBlank()) { onDone(); return }
        val id = "aurora-${++next}"
        callbacks.clear()
        callbacks[id] = onDone
        _speaking.value = true
        val engine = tts ?: TextToSpeech(app, this).also { tts = it }
        if (ready) engine.speak(text, TextToSpeech.QUEUE_FLUSH, null, id) else pending = id to text
    }

    override fun onInit(status: Int) {
        val engine = tts ?: return
        ready = status == TextToSpeech.SUCCESS
        if (!ready) { pending = null; engine.shutdown(); tts = null; finished(null, run = true); return }
        if (engine.setLanguage(Locale.ITALY) < TextToSpeech.LANG_AVAILABLE) engine.setLanguage(Locale.getDefault())
        engine.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
            override fun onStart(utteranceId: String?) {}
            override fun onDone(utteranceId: String?) { main.post { finished(utteranceId, run = true) } }
            @Deprecated("Deprecated in Java") override fun onError(utteranceId: String?) { main.post { finished(utteranceId, run = true) } }
            override fun onStop(utteranceId: String?, interrupted: Boolean) { main.post { finished(utteranceId, run = false) } }
        })
        pending?.let { (id, text) -> pending = null; engine.speak(text, TextToSpeech.QUEUE_FLUSH, null, id) }
    }

    /** [id] null means every pending utterance (the engine failed to start). */
    private fun finished(id: String?, run: Boolean) {
        val cb = if (id == null) callbacks.values.firstOrNull().also { callbacks.clear() } else callbacks.remove(id)
        // The callback goes first: it may start listening for a reply before "speaking" turns off and the wake
        // word listener would start in its place.
        if (run) cb?.invoke()
        if (callbacks.isEmpty()) _speaking.value = false
    }

    fun stop() { pending = null; callbacks.clear(); _speaking.value = false; tts?.stop() }

    fun shutdown() { stop(); tts?.shutdown(); tts = null; ready = false }

    private companion object { const val KEY_SPEAK = "speak_replies" }
}
