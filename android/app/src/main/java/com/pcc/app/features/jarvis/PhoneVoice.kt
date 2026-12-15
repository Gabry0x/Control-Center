package com.pcc.app.features.jarvis

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioManager
import android.media.MediaPlayer
import android.media.audiofx.Visualizer
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import android.speech.tts.Voice
import android.util.Log
import com.pcc.core.jarvis.AuroraSpeech
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.launch
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.io.File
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

    private val _engineName = MutableStateFlow(prefs.getString(KEY_ENGINE, null))
    /** The speech engine chosen in the settings (app package, e.g. Google's or SherpaTTS), null = the phone's default. */
    val engineName: StateFlow<String?> = _engineName.asStateFlow()
    private val _engines = MutableStateFlow<List<VoiceOption>>(emptyList())
    /** The speech engines installed on this phone (name = package, label = app name). */
    val engines: StateFlow<List<VoiceOption>> = _engines.asStateFlow()
    private val _activeEngine = MutableStateFlow<String?>(null)
    /** The engine actually in use (the chosen one, or the phone's default), known once it's ready. */
    val activeEngine: StateFlow<String?> = _activeEngine.asStateFlow()
    private val _voiceName = MutableStateFlow(prefs.getString(KEY_VOICE, null))
    /** The voice chosen in the settings (Android voice name), null = the phone's default Italian voice. */
    val voiceName: StateFlow<String?> = _voiceName.asStateFlow()
    private val _voices = MutableStateFlow<List<VoiceOption>?>(null)
    /** The Italian voices installed on this phone, once the engine is ready (null = not loaded yet). */
    val voices: StateFlow<List<VoiceOption>?> = _voices.asStateFlow()

    private val _cloudPreset = MutableStateFlow(CloudPreset.byId(prefs.getString(KEY_CLOUD, CloudPreset.ELSA_DECISA.id)))
    /** The Microsoft neural voice chosen in the settings (read on the PC by edge-tts), null = a voice of the phone. */
    val cloudPreset: StateFlow<CloudPreset?> = _cloudPreset.asStateFlow()
    private val _cloudError = MutableStateFlow<String?>(null)
    /** Why the neural voice last failed (Aurora then used the phone's voice), null = working. */
    val cloudError: StateFlow<String?> = _cloudError.asStateFlow()
    private val _geminiVoice = MutableStateFlow(prefs.getString(KEY_GEMINI, GeminiVoices.DEFAULT)?.takeIf { it != OFF })
    /** Gemini voice tried first (free AI Studio requests), null = straight to [cloudPreset]. */
    val geminiVoice: StateFlow<String?> = _geminiVoice.asStateFlow()
    private val _lastProvider = MutableStateFlow<String?>(null)
    /** Who read the last sentence: "gemini", "edge" or "phone". */
    val lastProvider: StateFlow<String?> = _lastProvider.asStateFlow()
    /**
     * Asks the PC for the audio of some text (set by [JarvisController]): preset, Gemini voice (null = none), only
     * ("gemini"/"edge"/null), text. Throws with a readable message.
     */
    var cloudFetch: (suspend (CloudPreset, String?, String?, String) -> CloudAudio)? = null
    /** After a failure the phone's voice is used for a while, so every sentence doesn't wait for a timeout. */
    private var cloudDownUntil = 0L
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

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

    private fun newEngine(): TextToSpeech {
        ready = false
        return TextToSpeech(app, this, _engineName.value).also { tts = it }
    }

    /** Switches to speech engine [pkg] (null = phone default); the voice goes back to that engine's default. */
    fun setEngine(pkg: String?) {
        if (pkg == _engineName.value) return
        stop()
        _engineName.value = pkg
        _voices.value = null
        prefs.edit().apply { if (pkg == null) remove(KEY_ENGINE) else putString(KEY_ENGINE, pkg) }.remove(KEY_VOICE).apply()
        _voiceName.value = null
        tts?.shutdown(); tts = null; ready = false
        newEngine()
    }

    /** Starts the engine (if needed) so that [voices] gets the list of the phone's voices. */
    fun loadVoices() {
        val engine = tts ?: newEngine()
        if (ready) _voices.value = listVoices(engine)
    }

    /** Uses [name] for every answer from now on (null = default voice). Stored on the phone. */
    fun setVoice(name: String?) {
        _voiceName.value = name
        prefs.edit().apply { if (name == null) remove(KEY_VOICE) else putString(KEY_VOICE, name) }.apply()
        tts?.takeIf { ready }?.let { applyVoice(it) }
    }

    /** Reads a short sample with voice [name] (null = default) without changing the chosen one. */
    fun preview(name: String?) {
        stop()
        val engine = tts ?: newEngine()
        if (!ready) return
        applyVoice(engine, name)
        say(engine, PREVIEW_TEXT, "preview-${++next}")
        applyVoice(engine) // the chosen voice is back for the next answer
    }

    private fun listVoices(engine: TextToSpeech): List<VoiceOption> {
        val all = runCatching { engine.voices.orEmpty() }.getOrDefault(emptySet())
            .filter { it.locale.language == "it" && TextToSpeech.Engine.KEY_FEATURE_NOT_INSTALLED !in it.features.orEmpty() }
        val sorted = all.sortedWith(compareBy<Voice>({ it.isNetworkConnectionRequired }, { -it.quality }, { it.name }))
        return sorted.mapIndexed { i, v ->
            val where = if (v.isNetworkConnectionRequired) "online" else "sul telefono"
            val quality = if (v.quality >= Voice.QUALITY_VERY_HIGH) ", alta qualità" else ""
            val country = v.locale.country.takeIf { it.isNotEmpty() && it != "IT" }?.let { " ($it)" }.orEmpty()
            VoiceOption(v.name, "Voce ${i + 1}$country · $where$quality")
        }
    }

    /** Sets the chosen voice ([name] given = that one); falls back to Italian, then the phone's language. */
    private fun applyVoice(engine: TextToSpeech, name: String? = _voiceName.value) {
        val voice = name?.let { n -> runCatching { engine.voices?.firstOrNull { it.name == n } }.getOrNull() }
        if (voice != null && runCatching { engine.setVoice(voice) }.getOrDefault(TextToSpeech.ERROR) == TextToSpeech.SUCCESS) return
        if (engine.setLanguage(Locale.ITALY) < TextToSpeech.LANG_AVAILABLE) engine.setLanguage(Locale.getDefault())
    }

    /** Uses the neural voice [preset] when Gemini can't (null = the phone's voice chosen above). */
    fun setCloudPreset(preset: CloudPreset?) {
        _cloudPreset.value = preset
        prefs.edit().putString(KEY_CLOUD, preset?.id ?: OFF).apply()
        _cloudError.value = null
        cloudDownUntil = 0
    }

    /** Gemini voice used first (null = don't use Gemini). */
    fun setGeminiVoice(name: String?) {
        _geminiVoice.value = name
        prefs.edit().putString(KEY_GEMINI, name ?: OFF).apply()
        _cloudError.value = null
        cloudDownUntil = 0
    }

    /** Called when the PC used Elsa instead of Gemini (limit near, error): shown in the settings. */
    fun noteGeminiSkipped(reason: String?) { if (reason != null) _cloudError.value = "Gemini: $reason" }

    /** Reads a short sample with the Edge voice [preset] only. */
    fun previewCloud(preset: CloudPreset) = previewRemote(Remote(preset, null, "edge"))

    /** Reads a short sample with the Gemini voice [name] only (uses one of today's free requests). */
    fun previewGemini(name: String) = previewRemote(Remote(_cloudPreset.value ?: CloudPreset.ELSA_DECISA, name, "gemini"))

    private fun previewRemote(remote: Remote) {
        stop()
        _cloudError.value = null
        cloudSay(PREVIEW_TEXT, "preview-${++next}", flush = true, remote = remote, preview = true)
    }

    private fun remote(): Remote? {
        val preset = _cloudPreset.value
        val gemini = _geminiVoice.value
        if (preset == null && gemini == null) return null
        return Remote(preset ?: CloudPreset.ELSA_DECISA, gemini, if (preset == null) "gemini" else null)
    }

    private fun cloudActive() = remote() != null && cloudFetch != null && System.currentTimeMillis() >= cloudDownUntil

    /** Reads with the phone's own engine (created on first use; sentences wait in [queued] until it's ready). */
    private fun phoneSay(text: String, id: String, mode: Int) {
        _lastProvider.value = "phone"
        val engine = tts ?: newEngine()
        if (ready) say(engine, text, id, mode) else queued.add(id to text)
    }

    // ------------------------------------------------------------------ voice from the PC (Gemini, then Elsa)

    private data class Remote(val preset: CloudPreset, val gemini: String?, val only: String?)

    /**
     * Text asked to the PC as one request. Sentences that arrive while earlier audio is still being fetched or played
     * join the next clip that hasn't been asked yet, so a long answer costs two or three requests, not one per sentence
     * (Gemini's free tier counts requests).
     */
    private class Clip(val remote: Remote, val preview: Boolean) {
        val ids = mutableListOf<String>()
        val text = StringBuilder()
        var audio: Deferred<CloudAudio?>? = null
    }
    private val clips = ArrayDeque<Clip>()
    private var playing: Clip? = null
    private var player: MediaPlayer? = null

    private fun cloudSay(text: String, id: String, flush: Boolean, remote: Remote? = remote(), preview: Boolean = false) {
        if (flush) stopCloud()
        if (remote == null || cloudFetch == null) { phoneSay(text, id, if (flush) TextToSpeech.QUEUE_FLUSH else TextToSpeech.QUEUE_ADD); return }
        val open = clips.lastOrNull()?.takeIf { it.audio == null && !it.preview && !preview && it.remote == remote }
        val clip = open ?: Clip(remote, preview).also { clips.addLast(it) }
        clip.ids += id
        if (clip.text.isNotEmpty()) clip.text.append(' ')
        clip.text.append(text)
        pump()
    }

    /** Asks the first clip at once, the second only once the first is playing; then plays the first when ready. */
    private fun pump() {
        clips.getOrNull(0)?.let { fetch(it) }
        if (player != null) clips.getOrNull(1)?.let { fetch(it) }
        if (playing == null) playNext()
    }

    private fun fetch(clip: Clip) {
        if (clip.audio != null) return
        val f = cloudFetch ?: return
        val text = clip.text.toString()
        clip.audio = scope.async {
            try { f(clip.remote.preset, clip.remote.gemini, clip.remote.only, text) } catch (e: CancellationException) { throw e } catch (e: Exception) {
                _cloudError.value = e.message ?: e.javaClass.simpleName
                null
            }
        }
    }

    private fun playNext() {
        val clip = clips.firstOrNull() ?: return
        val audio = clip.audio ?: return
        playing = clip
        scope.launch {
            val result = try { audio.await() } catch (e: CancellationException) { return@launch }
            if (playing !== clip) return@launch
            if (result == null) {
                if (clip.preview) { clips.remove(clip); playing = null; clip.ids.forEach { finished(it, run = false) } } else fallBack()
                return@launch
            }
            play(clip, result)
        }
    }

    /** The PC couldn't give any voice: this text and the rest are read by the phone, and for 5 minutes new ones too. */
    private fun fallBack() {
        Log.i("Aurora", "Voice from the PC unavailable, using the phone's voice: ${_cloudError.value}")
        cloudDownUntil = System.currentTimeMillis() + 5 * 60_000
        val rest = clips.toList()
        rest.forEach { it.audio?.cancel() }
        clips.clear(); playing = null
        rest.forEach { c ->
            // One utterance for the clip's sentences: it ends with the last one's id and starts at the first one's offset.
            offsets[c.ids.first()]?.let { offsets[c.ids.last()] = it }
            c.ids.dropLast(1).forEach { callbacks.remove(it); offsets.remove(it) }
            phoneSay(c.text.toString(), c.ids.last(), TextToSpeech.QUEUE_ADD)
        }
    }

    private fun play(clip: Clip, audio: CloudAudio) {
        val file = File(app.cacheDir, "aurora-voice-${clip.ids.first()}.${audio.ext}")
        val mp = MediaPlayer()
        try {
            file.writeBytes(audio.bytes)
            mp.setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_ASSISTANT).setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build())
            if (session != AudioManager.ERROR) mp.audioSessionId = session
            mp.setDataSource(file.absolutePath)
        } catch (e: Exception) {
            mp.release(); file.delete()
            _cloudError.value = "audio non riproducibile: ${e.message}"
            fallBack(); return
        }
        _lastProvider.value = audio.provider
        if (audio.provider == "gemini") _cloudError.value = null
        mp.setOnPreparedListener { if (player === mp) { it.start(); started(clip.ids.first()); pump() } }
        mp.setOnCompletionListener { clipDone(clip, mp, file) }
        mp.setOnErrorListener { _, _, _ -> clipDone(clip, mp, file); true }
        player = mp
        mp.prepareAsync()
    }

    private fun clipDone(clip: Clip, mp: MediaPlayer, file: File) {
        if (player === mp) player = null
        runCatching { mp.release() }
        file.delete()
        if (playing !== clip) return
        clips.remove(clip); playing = null
        clip.ids.forEach { finished(it, run = true) }
        pump()
    }

    private fun stopCloud() {
        clips.forEach { it.audio?.cancel() }
        clips.clear(); playing = null
        player?.let { runCatching { it.stop() }; runCatching { it.release() } }
        player = null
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
        if (cloudActive()) { cloudSay(text, id, flush = true); return }
        val engine = tts ?: newEngine()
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
        if (cloudActive() || clips.isNotEmpty()) cloudSay(sentence, id, flush = false) else phoneSay(sentence, id, TextToSpeech.QUEUE_ADD)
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
        if (!ready) { _voices.value = emptyList(); pending = null; engine.shutdown(); tts = null; finished(null, run = true); return }
        applyVoice(engine)
        _voices.value = listVoices(engine)
        _activeEngine.value = _engineName.value ?: runCatching { engine.defaultEngine }.getOrNull()
        _engines.value = runCatching { engine.engines.map { VoiceOption(it.name, it.label ?: it.name) } }.getOrDefault(emptyList())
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
        pending = null; callbacks.clear(); _speaking.value = false; tts?.stop(); stopCloud(); stopMeter()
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

    private companion object {
        const val KEY_SPEAK = "speak_replies"
        const val KEY_VOICE = "voice_name"
        const val KEY_ENGINE = "voice_engine"
        const val KEY_CLOUD = "voice_cloud"
        const val KEY_GEMINI = "voice_gemini"
        const val OFF = "off"
        const val PREVIEW_TEXT = "Ciao, sono Aurora. Ti parlerò con questa voce."
    }
}

/** A voice to choose in the settings: [name] is Android's id, [label] what the user reads. */
data class VoiceOption(val name: String, val label: String)
