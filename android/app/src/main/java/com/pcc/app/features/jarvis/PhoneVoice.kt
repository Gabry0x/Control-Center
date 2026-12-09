package com.pcc.app.features.jarvis

import android.content.Context
import android.speech.tts.TextToSpeech
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.util.Locale

/**
 * JARVIS's voice lives on the phone: Android's own text-to-speech reads the answers (and the system speech
 * recognizer, started from the screen, turns speech into the request). Nothing audio-related runs on the PC, so the
 * agent's RAM stays where it is. The engine is created on first use and released by [shutdown].
 */
class PhoneVoice(context: Context) : TextToSpeech.OnInitListener {
    private val app = context.applicationContext
    private val prefs = app.getSharedPreferences("jarvis", Context.MODE_PRIVATE)
    private val _speakReplies = MutableStateFlow(prefs.getBoolean(KEY_SPEAK, true))
    /** Read JARVIS's answers aloud. Stored on the phone. */
    val speakReplies: StateFlow<Boolean> = _speakReplies.asStateFlow()

    private var tts: TextToSpeech? = null
    private var ready = false
    private var pending: String? = null

    fun setSpeakReplies(on: Boolean) {
        _speakReplies.value = on
        prefs.edit().putBoolean(KEY_SPEAK, on).apply()
        if (!on) stop()
    }

    fun speak(text: String) {
        if (!_speakReplies.value || text.isBlank()) return
        val engine = tts ?: TextToSpeech(app, this).also { tts = it }
        if (ready) engine.speak(text, TextToSpeech.QUEUE_FLUSH, null, "jarvis") else pending = text
    }

    override fun onInit(status: Int) {
        val engine = tts ?: return
        ready = status == TextToSpeech.SUCCESS
        if (!ready) return
        if (engine.setLanguage(Locale.ITALY) < TextToSpeech.LANG_AVAILABLE) engine.setLanguage(Locale.getDefault())
        pending?.let { pending = null; speak(it) }
    }

    fun stop() { tts?.stop() }

    fun shutdown() { tts?.shutdown(); tts = null; ready = false }

    private companion object { const val KEY_SPEAK = "speak_replies" }
}
