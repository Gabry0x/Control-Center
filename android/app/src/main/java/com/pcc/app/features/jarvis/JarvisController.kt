package com.pcc.app.features.jarvis

import android.media.AudioManager
import android.media.ToneGenerator
import android.speech.SpeechRecognizer
import com.pcc.app.net.ConnectionState
import com.pcc.app.net.EventsClient
import com.pcc.core.agent.AgentClient
import com.pcc.core.jarvis.Conversation
import com.pcc.core.jarvis.JarvisReducer
import com.pcc.core.jarvis.JarvisUi
import com.pcc.core.jarvis.HeardRequest
import com.pcc.core.jarvis.WakePhrase
import com.pcc.core.jarvis.aiProblems
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import java.util.UUID
import kotlin.math.roundToLong
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.intOrNull

/**
 * The phone side of Aurora. Aurora itself (AI through the Gemini API, tools) runs on the PC; here we mirror its state
 * from the live events, send requests (typed or spoken), speak the answers with [voice] and answer confirmations.
 * The AI key never comes back to the phone once saved.
 *
 * Listening ([ears]) is all on the phone, with [input]:
 * - WAKE: while the wake word is on, the phone waits for "Aurora, svegliati" (one short recognition after another,
 *   paused while Aurora talks or works), with the app open or, through [AuroraListenService], in the background;
 * - REQUEST: after the wake phrase or the mic button the next thing said is sent as the request; after the answer to a
 *   spoken request the microphone stays open a few seconds for a follow-up, with no wake phrase ([Conversation]);
 * - INTERRUPT: while Aurora talks (wake word on, on-device recognizer only) "basta" or "Aurora" stop her.
 * With the wake word off, nothing listens while the app is in the background. WAKE uses only the on-device recognizer
 * (nothing said before the wake phrase leaves the phone); without the offline Italian it pauses ([wakeOnDevice]).
 */
class JarvisController(
    private val agent: () -> AgentClient?,
    events: EventsClient,
    private val scope: CoroutineScope,
    val voice: PhoneVoice,
    private val input: VoiceInput,
    /** Timings of each request (where the seconds go), written to the app's diagnostics log. */
    private val log: (String) -> Unit = {},
    /** Where the phone is (the weather widget's place), sent with each request for the briefing's weather; null = unknown. */
    private val place: () -> JsonObject? = { null },
) {
    enum class Ears { OFF, WAKE, REQUEST, INTERRUPT }

    private val _followUp = MutableStateFlow(false)
    /** Listening for a follow-up after an answer: nothing needs to be said first. */
    val followUp: StateFlow<Boolean> = _followUp.asStateFlow()

    private val _ui = MutableStateFlow(JarvisUi())
    val ui: StateFlow<JarvisUi> = _ui.asStateFlow()

    private val _ears = MutableStateFlow(Ears.OFF)
    /** What the phone's microphone is doing for Aurora. */
    val ears: StateFlow<Ears> = _ears.asStateFlow()
    private val _phrases = MutableStateFlow<List<com.pcc.core.jarvis.AuroraPhrase>>(emptyList())
    /** The user's own phrases, as the PC has them ("buonanotte Aurora" → spegni il PC). */
    val phrases: StateFlow<List<com.pcc.core.jarvis.AuroraPhrase>> = _phrases.asStateFlow()
    @Volatile private var phraseKeys: Set<String> = emptySet()

    /** The list as the PC saved it: also the phrases that wake Aurora when said with her name. */
    fun setPhrases(list: List<com.pcc.core.jarvis.AuroraPhrase>) {
        _phrases.value = list
        phraseKeys = list.flatMap { it.phrases }.map(WakePhrase::key).filter { it.isNotEmpty() }.toSet()
    }

    private val _heard = MutableStateFlow<String?>(null)
    /** The words heard so far while listening for a request. */
    val heard: StateFlow<String?> = _heard.asStateFlow()
    private val _wakeWord = MutableStateFlow(input.wakeWord)
    val wakeWord: StateFlow<Boolean> = _wakeWord.asStateFlow()
    private val _asking = MutableStateFlow(false)
    /** A request is on its way to the PC. */
    val asking: StateFlow<Boolean> = _asking.asStateFlow()
    private val _micLevel = MutableStateFlow(0f)
    /** Loudness of the user's voice while Aurora listens for a request, 0..1 (from the speech recognizer). */
    val micLevel: StateFlow<Float> = _micLevel.asStateFlow()
    private val _awakenedAt = MutableStateFlow(0L)
    /** When Aurora was last woken (wake phrase or mic button), for the hologram's materialization. */
    val awakenedAt: StateFlow<Long> = _awakenedAt.asStateFlow()
    private val _wakeEvents = MutableSharedFlow<Unit>(extraBufferCapacity = 1)
    /** "Aurora, svegliati" was heard: the app opens Aurora's screen. */
    val wakeEvents: SharedFlow<Unit> = _wakeEvents.asSharedFlow()
    private val _wakeOnDevice = MutableStateFlow(VoiceInput.OnDeviceWake.READY)
    /** Whether the wake phrase can be heard on the phone only; otherwise the waiting is paused and the app says why. */
    val wakeOnDevice: StateFlow<VoiceInput.OnDeviceWake> = _wakeOnDevice.asStateFlow()
    private val _notices = MutableSharedFlow<String>(extraBufferCapacity = 4)
    /** Errors to show to the user (requests that failed, microphone problems). */
    val notices: SharedFlow<String> = _notices.asSharedFlow()

    private var appVisible = false
    private var backgroundListening = false
    /** The microphone may be used: the app is on screen or the listening service is running. */
    private val foreground get() = appVisible || backgroundListening
    /** Starts/stops the background listening service when the wake word changes (set by the app container). */
    var onWakeWordChanged: (Boolean) -> Unit = {}
    private var failures = 0
    /** Until when the wake waiting stays closed after her voice. */
    private var quietUntil = 0L
    private var retry: Job? = null

    /** The neural voice's sentences asked to the PC: when, how long the PC took and how ("cache", "worker", "cli"). */
    private class VoiceFetch(val at: Long, val ms: Long, val source: String?)
    private val voiceFetches = ArrayDeque<VoiceFetch>()

    /** Called once for every new confirmation the PC asks for (a system notification when the app is in background). */
    var onConfirmationRequested: (com.pcc.core.jarvis.JarvisConfirmation) -> Unit = {}
    private val notifiedConfirmations = mutableSetOf<String>()

    init {
        scope.launch {
            ui.collect { u ->
                u.confirmations.filter { notifiedConfirmations.add(it.id) }.forEach { runCatching { onConfirmationRequested(it) } }
                notifiedConfirmations.retainAll(u.confirmations.map { it.id }.toSet())
                if (spokenQuestion != null && u.confirmations.none { it.id == spokenQuestion }) endSpokenQuestion()
                if (spokenQuestion == null) u.confirmations.firstOrNull { it.voice && it.id !in askedByVoice }?.let(::askByVoice)
            }
        }
        // Aurora's neural voice: each sentence is read on the PC (edge-tts) and played by the phone.
        voice.cloudFetch = { preset, text ->
            val client = agent() ?: throw java.io.IOException("PC non collegato")
            val askedAt = System.currentTimeMillis()
            val r = client.jarvisTts(text, preset.voice, preset.rate, preset.pitch) as? JsonObject
            voiceFetches.addLast(VoiceFetch(askedAt, System.currentTimeMillis() - askedAt, (r?.get("source") as? JsonPrimitive)?.contentOrNull))
            while (voiceFetches.size > 12) voiceFetches.removeFirst()
            val audio = (r?.get("audio") as? JsonPrimitive)?.contentOrNull
            if ((r?.get("ok") as? JsonPrimitive)?.booleanOrNull != true || audio == null)
                throw java.io.IOException((r?.get("error") as? JsonPrimitive)?.contentOrNull ?: "voce non disponibile")
            android.util.Base64.decode(audio, android.util.Base64.DEFAULT)
        }
        scope.launch {
            events.jarvisEvents.collect { (type, data) ->
                when (type) {
                    "speak" -> onSpeak(data as? JsonObject)
                    // Like the briefing: only the phone that asked shows where the browser is.
                    "browse" -> if (_asking.value) JarvisReducer.browse(data).let { b -> if (b?.running != true || !browseHidden) _browse.value = b }
                    "briefing" -> onBriefing(data)
                    "circuit" -> ((data as? JsonObject)?.get("id") as? JsonPrimitive)?.contentOrNull?.let { _circuitEvents.tryEmit(it) }
                    else -> _ui.update { JarvisReducer.apply(it, type, data) }
                }
            }
        }
        scope.launch { events.state.collect { if (it == ConnectionState.CONNECTED) refresh(); resumeWaiting() } }
        scope.launch {
            var talking = false
            voice.speaking.collect {
                // Right after her voice the waiting starts a moment later, so it doesn't hear her last word.
                if (talking && !it) quietUntil = System.currentTimeMillis() + Conversation.SETTLE_MS
                talking = it
                resumeWaiting()
            }
        }
    }

    private fun client() = agent() ?: throw IllegalStateException("Nessun PC collegato")

    suspend fun refresh() {
        val c = agent() ?: return
        runCatching { c.jarvisState() }
            .onSuccess { _ui.value = JarvisReducer.fromState(it) }
            .onFailure { e -> _ui.update { it.copy(loaded = true, error = if (e.message?.contains("404") == true || e.message?.contains("Agent error 404") == true) "Aggiorna l'agent sul PC per usare Aurora" else e.message) } }
        // An older agent has no phrases (404): nothing to wake on but the usual phrases.
        runCatching { c.auroraPhrases() }.onSuccess { setPhrases(it.phrases) }
    }

    private val _browse = MutableStateFlow<com.pcc.core.jarvis.BrowserProgress?>(null)
    /** The browser task of this phone's request: running, then its answer until closed. */
    val browse: StateFlow<com.pcc.core.jarvis.BrowserProgress?> = _browse.asStateFlow()
    private var browseHidden = false
    /** Also while it runs (back): the task goes on, and its answer is still shown at the end. */
    fun closeBrowse() { browseHidden = _browse.value?.running == true; _browse.value = null }

    /** The data of the briefing being said, and the voice that was speaking before it (not part of it). */
    data class Briefing(val cards: com.pcc.core.home.BriefingCards, val speechBefore: Int?)

    private val _briefing = MutableStateFlow<Briefing?>(null)
    val briefing: StateFlow<Briefing?> = _briefing.asStateFlow()
    private val _briefingEvents = MutableSharedFlow<Unit>(extraBufferCapacity = 1)
    /** A briefing this phone asked for is starting: its screen opens. */
    val briefingEvents: SharedFlow<Unit> = _briefingEvents.asSharedFlow()
    private var speechBefore: Int? = null

    private val _circuitEvents = MutableSharedFlow<String>(extraBufferCapacity = 1)
    /** Aurora has just made a circuit (its id): the preview opens. */
    val circuitEvents: SharedFlow<String> = _circuitEvents.asSharedFlow()

    private fun onBriefing(data: kotlinx.serialization.json.JsonElement?) {
        // Every phone connected to the PC gets the event: only the one that asked shows it.
        if (!_asking.value || data == null) return
        val cards = runCatching { briefingJson.decodeFromJsonElement(com.pcc.core.home.BriefingCards.serializer(), data) }.getOrNull() ?: return
        _briefing.value = Briefing(cards, speechBefore)
        _briefingEvents.tryEmit(Unit)
    }

    private val briefingJson = kotlinx.serialization.json.Json { ignoreUnknownKeys = true; coerceInputValues = true }

    /**
     * Sends a typed or spoken request. The answer also arrives as a "line" event; it's read aloud when enabled and,
     * when it ends with a question, the phone listens for the reply straight after.
     */
    private val _scanRequested = kotlinx.coroutines.flow.MutableStateFlow(0L)
    /** When the user last asked to scan a food package (0 = never): Aurora's screen opens the fridge scanner. */
    val scanRequested: kotlinx.coroutines.flow.StateFlow<Long> = _scanRequested
    fun scanHandled() { _scanRequested.value = 0L }

    fun submit(text: String) = submit(text, spokenRequest = false, followUp = false)

    /** Stopped (by voice or touch) while the answer was still coming: what arrives later is not read. */
    private var muted = false
    /** "Aurora" said over an answer still coming: listen again as soon as it has arrived. */
    private var listenAfterAnswer = false

    /** [spokenRequest]: the answer is followed by a follow-up listen. [followUp]: heard with the microphone left open. */
    private fun submit(text: String, spokenRequest: Boolean, followUp: Boolean) {
        val request = text.trim()
        if (request.isEmpty() || _asking.value) return
        // «scansiona una confezione», «aggiungi una scadenza»: the fridge scanner opens on the phone, nothing goes to the PC.
        if (com.pcc.core.commands.FridgeController.isScanRequest(request)) { _scanRequested.value = System.currentTimeMillis(); resumeWaiting(); return }
        val heardAt = System.currentTimeMillis()
        val recognitionMs = input.endOfSpeechAt.takeIf { it > 0 && heardAt - it < 30_000 }?.let { heardAt - it }
        scope.launch {
            _asking.value = true
            muted = false
            listenAfterAnswer = false
            voice.stop()
            speechBefore = voice.speech.value?.id
            _briefing.value = null
            _browse.value = null
            browseHidden = false
            resumeWaiting()
            val rid = UUID.randomUUID().toString().take(12)
            streamRid = rid
            streamed = 0
            val response = runCatching { client().jarvisAsk(request, rid, runCatching { place() }.getOrNull(), followUp) as? JsonObject }
            val answeredAt = System.currentTimeMillis()
            endSpokenQuestion()
            _asking.value = false
            // The end of the task may have been lost (connection): don't leave "sta navigando" on screen.
            _browse.update { it?.takeUnless { b -> b.running } }
            response.onSuccess { o ->
                logAiProblems(request, o?.get("timing") as? JsonObject)
                val a = (o?.get("answer") as? JsonPrimitive)?.contentOrNull.orEmpty()
                val spoken = (o?.get("spoken") as? JsonPrimitive)?.intOrNull ?: 0
                val question = WakePhrase.asksQuestion(a)
                val after: () -> Unit = {
                    logTiming(request, recognitionMs, heardAt, answeredAt, o?.get("timing") as? JsonObject)
                    if (spokenRequest || question) listenForFollowUp(a, question) else resumeWaiting()
                }
                if ((o?.get("ignored") as? JsonPrimitive)?.booleanOrNull == true) {
                    // The PC's AI judged it was not said to Aurora: nothing is said, the conversation is over.
                    streamRid = null
                    _notices.tryEmit(NOT_FOR_ME)
                    resumeWaiting()
                } else if (muted) {
                    streamRid = null
                    if (listenAfterAnswer) listenForFollowUp(a, question) else resumeWaiting()
                } else if (spoken > 0 && streamed > 0) {
                    // The last sentences may come on the live connection a moment after the HTTP answer.
                    withTimeoutOrNull(1_500) { while (streamed < spoken) delay(40) }
                    streamRid = null
                    voice.endStream(after)
                } else {
                    streamRid = null
                    voice.speak(a, after)
                }
            }.onFailure {
                streamRid = null
                voice.stop()
                _notices.tryEmit("✗ " + (it.message ?: "Aurora non ha risposto"))
                resumeWaiting()
            }
        }
    }

    /** The question being asked out loud (its answer is listened for), and the ones already asked. */
    private var spokenQuestion: String? = null
    private val askedByVoice = mutableSetOf<String>()

    /**
     * A question from the browser while a request of this phone is running: Aurora says it and listens, so "sì" or "no"
     * is enough; the buttons on screen still work.
     */
    private fun askByVoice(question: com.pcc.core.jarvis.JarvisConfirmation) {
        if (!_asking.value || !foreground || !canListen()) return
        askedByVoice.add(question.id)
        spokenQuestion = question.id
        // No "basta" while she asks: it would cut the question and nobody would listen for the answer.
        if (_ears.value == Ears.INTERRUPT) { input.cancel(); _ears.value = Ears.OFF }
        // The answer that follows is said whole: the sentences streamed so far are cut by the question.
        streamRid = null
        streamed = 0
        voice.speak(question.message) { listenForAnswer(question.id, 0) }
    }

    private fun listenForAnswer(id: String, tries: Int) {
        if (spokenQuestion != id || !foreground) return
        _ears.value = Ears.REQUEST
        _heard.value = null
        input.listen(wake = false, onPartial = { _heard.value = it }, onLevel = { _micLevel.value = it }) { attempt ->
            if (_ears.value != Ears.REQUEST || spokenQuestion != id) return@listen
            _ears.value = Ears.OFF
            _heard.value = null
            _micLevel.value = 0f
            val outcome = HeardRequest.resolve(attempt, tries > 0)
            scope.launch {
                val answer = (outcome as? HeardRequest.Outcome.Send)?.let { heard ->
                    runCatching { client().jarvisSay(id, heard.text) as? JsonObject }.getOrNull()
                        ?.let { (it["answer"] as? JsonPrimitive)?.contentOrNull }
                }
                // Silence or something else: listen twice more, then only the buttons.
                if (answer != "yes" && answer != "no" && tries < 2) { delay(300); listenForAnswer(id, tries + 1) }
            }
        }
    }

    private fun endSpokenQuestion() {
        if (spokenQuestion == null) return
        spokenQuestion = null
        voice.stop()
        if (_ears.value == Ears.REQUEST) { input.cancel(); _ears.value = Ears.OFF; _heard.value = null; _micLevel.value = 0f }
    }

    /** Request being answered and how many of its sentences arrived (the PC sends them while it writes). */
    private var streamRid: String? = null
    private var streamed = 0

    private fun onSpeak(data: JsonObject?) {
        val rid = streamRid ?: return
        val o = data ?: return
        if ((o["rid"] as? JsonPrimitive)?.contentOrNull != rid) return
        val text = (o["text"] as? JsonPrimitive)?.contentOrNull ?: return
        if (streamed == 0) voice.beginStream()
        streamed++
        voice.streamSentence(text)
    }

    /**
     * The real errors of the AI, written to the diagnostics log as soon as the answer arrives (also when the voice is
     * then interrupted): each endpoint's code and text when nobody could answer, and why the backup took over.
     */
    private fun logAiProblems(request: String, timing: JsonObject?) {
        aiProblems(timing).forEach { log("«${request.take(40)}» · $it") }
    }

    private fun logTiming(request: String, recognitionMs: Long?, heardAt: Long, answeredAt: Long, timing: JsonObject?) {
        fun n(key: String) = (timing?.get(key) as? JsonPrimitive)?.doubleOrNull?.roundToLong()
        val voiceMs = voice.lastStartedAt.takeIf { it >= heardAt }?.let { it - heardAt }
        // First sentence of this answer read by the PC: "voce Elsa 420 ms (già pronta)".
        val firstClip = voiceFetches.firstOrNull { it.at >= heardAt }?.let { f ->
            " · voce Elsa ${f.ms} ms" + when (f.source) { "cache" -> " (frase in memoria)"; "worker" -> " (motore pronto)"; "cli" -> " (avvio a ogni frase)"; else -> "" }
        }.orEmpty()
        val parallel = if ((timing?.get("parallel") as? JsonPrimitive)?.booleanOrNull == true) " · riserva in parallelo" else ""
        val where = when {
            timing == null -> ""
            (timing["local"] as? JsonPrimitive)?.booleanOrNull == true -> " · risposta del PC senza AI"
            else -> " · AI " + listOfNotNull((timing["tier"] as? JsonPrimitive)?.contentOrNull, (timing["model"] as? JsonPrimitive)?.contentOrNull).joinToString(" ")
        }
        log(
            "«${request.take(40)}»" +
                (recognitionMs?.let { " · riconoscimento $it ms" } ?: "") +
                (n("firstTextMs")?.let { " · prima frase dal PC $it ms" } ?: "") +
                (n("totalMs")?.let { " · PC $it ms" } ?: "") +
                " · risposta al telefono ${answeredAt - heardAt} ms" +
                (voiceMs?.let { " · voce dopo $it ms" } ?: "") + firstClip + where + parallel,
        )
    }

    // ------------------------------------------------------------------ listening

    /** The app came to the foreground or went to the background. */
    fun setForeground(on: Boolean) {
        if (on && !appVisible) { input.recheckOnDevice(); _wakeOnDevice.value = input.wakeOnDevice() } // maybe downloaded meanwhile
        appVisible = on
        if (!foreground) stopAll()
        resumeWaiting()
    }

    /** The listening service started or stopped: with it, the wake word keeps going with the app in the background. */
    fun setBackgroundListening(on: Boolean) {
        backgroundListening = on
        if (!foreground) stopAll()
        resumeWaiting()
    }

    private fun stopAll() { retry?.cancel(); endFollowUp(); input.destroyRecognizer(); _ears.value = Ears.OFF; _heard.value = null }

    fun askedMicPermission() = input.askedPermission
    fun markMicPermissionAsked() { input.askedPermission = true }

    /** Turns "Aurora, svegliati" on or off (the screen asks for the microphone permission first). */
    fun setWakeWord(on: Boolean) {
        input.wakeWord = on
        _wakeWord.value = on
        onWakeWordChanged(on && _wakeOnDevice.value == VoiceInput.OnDeviceWake.READY)
        resumeWaiting()
    }

    fun canListen() = input.hasPermission() && input.isAvailable()

    /** The background listening service may run: wake word on and the phone can hear it on-device. */
    fun wakeCanRun() = _wakeWord.value && _wakeOnDevice.value == VoiceInput.OnDeviceWake.READY

    /** Asks Android to download the offline Italian (Android 13+); false = the user does it from the settings. */
    fun downloadOfflineItalian(): Boolean = input.downloadItalian().also { if (it) { _wakeOnDevice.value = input.wakeOnDevice(); resumeWaiting() } }
    fun hasMicPermission() = input.hasPermission()

    /** Mic button, or a tap on Aurora while she talks: stop the voice at once and listen for a request. */
    fun listenNow() { mute(); endFollowUp(); voice.stop(); _awakenedAt.value = System.currentTimeMillis(); listenForRequest() }

    private fun mute() { if (_asking.value) { muted = true; streamRid = null } }

    /** Stops listening for a request (back to waiting for the wake phrase, if on). */
    fun stopListening() {
        if (_ears.value != Ears.REQUEST) return
        retry?.cancel()
        endFollowUp()
        input.cancel()
        _ears.value = Ears.OFF
        _heard.value = null
        _micLevel.value = 0f
        resumeWaiting()
    }

    /**
     * Listens for one request. A short request (one word) that the recognizer cut short is taken from the partial text,
     * and a start that failed by itself or a voice it didn't understand gets one more listen (see [HeardRequest]).
     */
    private fun listenForRequest(retried: Boolean = false) {
        if (!foreground || !canListen()) { resumeWaiting(); return }
        retry?.cancel()
        _ears.value = Ears.REQUEST
        _heard.value = null
        input.listen(wake = false, onPartial = { _heard.value = it }, onLevel = { _micLevel.value = it }) { attempt ->
            if (_ears.value != Ears.REQUEST) return@listen
            _ears.value = Ears.OFF
            _heard.value = null
            _micLevel.value = 0f
            when (val outcome = HeardRequest.resolve(attempt, retried)) {
                is HeardRequest.Outcome.Send -> submit(outcome.text, spokenRequest = true, followUp = false)
                is HeardRequest.Outcome.Retry -> {
                    log("ascolto ripetuto (errore ${attempt.error}, voce ${if (attempt.spoke) "sì" else "no"}, ${attempt.elapsedMs} ms)")
                    outcome.notice?.let { _notices.tryEmit(it) }
                    if (outcome.fresh) input.destroyRecognizer()
                    _ears.value = Ears.REQUEST // keeps the wake phrase from taking the microphone in between
                    retry = scope.launch { delay(if (outcome.fresh) 250L else 100L); retry = null; _ears.value = Ears.OFF; listenForRequest(retried = true) }
                }
                is HeardRequest.Outcome.Stop -> { outcome.notice?.let { _notices.tryEmit(it) }; resumeWaiting() }
            }
        }
    }

    /** The follow-up window: closes by itself when nobody starts speaking. */
    private var window: Job? = null

    private fun endFollowUp() { window?.cancel(); window = null; _followUp.value = false }

    /**
     * After an answer: listens a few seconds with no wake phrase. [spoken] is what Aurora has just said (her own words
     * coming back are thrown away); [question]: she asked something, so whatever is said is the answer. Otherwise the PC is
     * told it was heard with the microphone open, and may answer that it was not for Aurora.
     */
    private fun listenForFollowUp(spoken: String, question: Boolean) {
        if (!foreground || !canListen()) { resumeWaiting(); return }
        retry?.cancel()
        endFollowUp()
        _followUp.value = true
        val until = System.currentTimeMillis() + Conversation.FOLLOW_UP_MS
        window = scope.launch {
            delay(Conversation.FOLLOW_UP_MS)
            if (_heard.value == null && _ears.value == Ears.REQUEST) { window = null; stopListening() }
        }
        _ears.value = Ears.REQUEST // nobody else takes the microphone while her voice dies out
        _heard.value = null
        retry = scope.launch { delay(Conversation.SETTLE_MS); retry = null; if (_followUp.value) followUpAttempt(spoken, question, until) }
    }

    private fun followUpAttempt(spoken: String, question: Boolean, until: Long, restarted: Boolean = false) {
        _ears.value = Ears.REQUEST
        _heard.value = null
        input.listen(wake = false, onPartial = { _heard.value = it }, onLevel = { _micLevel.value = it }) { attempt ->
            if (_ears.value != Ears.REQUEST || !_followUp.value) return@listen
            _ears.value = Ears.OFF
            _heard.value = null
            _micLevel.value = 0f
            val text = (HeardRequest.resolve(attempt, retried = true) as? HeardRequest.Outcome.Send)?.text
                ?.let { Conversation.withoutEcho(it, spoken, attempt.speechAfterMs) }
            // Silence, or only her own voice: keep the microphone open until the window ends.
            if (text == null) {
                val failed = attempt.error != null && attempt.error != SpeechRecognizer.ERROR_NO_MATCH && attempt.error != SpeechRecognizer.ERROR_SPEECH_TIMEOUT
                val onlyHers = attempt.results.isNotEmpty() || attempt.partial != null
                if (!failed && onlyHers && until - System.currentTimeMillis() > 1_500) followUpAttempt(spoken, question, until, restarted)
                // Right after swapping recognizers the first start can fail by itself: once more with a new one.
                else if (failed && !restarted) {
                    input.destroyRecognizer()
                    _ears.value = Ears.REQUEST
                    retry = scope.launch { delay(250); retry = null; if (_followUp.value) followUpAttempt(spoken, question, until, restarted = true) }
                }
                else { endFollowUp(); resumeWaiting() }
                return@listen
            }
            endFollowUp()
            when {
                Conversation.closes(text, question) -> resumeWaiting()
                question -> submit(text, spokenRequest = true, followUp = false)
                // Everything else goes to the PC, marked: its AI knows the conversation and judges whether it was for her.
                else -> submit(text, spokenRequest = true, followUp = true)
            }
        }
    }

    /** "Basta" can be said over her voice: only where the waiting makes no start/stop sounds. */
    fun interruptsByVoice() = _wakeWord.value && canListen() && input.silentWaiting()

    private fun canInterrupt() = foreground && voice.speaking.value && !voice.holding && spokenQuestion == null && interruptsByVoice()

    /** While she talks: the on-device recognizer only waits for "basta" or "Aurora". */
    private fun listenForInterrupt() {
        if (_ears.value == Ears.INTERRUPT || retry?.isActive == true) return
        _ears.value = Ears.INTERRUPT
        val started = input.listenContinuously(onText = { texts, _ ->
            if (_ears.value != Ears.INTERRUPT) return@listenContinuously
            val what = texts.map { Conversation.interrupt(it, voice.speech.value?.text.orEmpty()) }.firstOrNull { it != Conversation.Interrupt.NONE }
                ?: return@listenContinuously
            input.cancel()
            _ears.value = Ears.OFF
            mute()
            voice.stop()
            when {
                what == Conversation.Interrupt.STOP -> resumeWaiting()
                _asking.value -> listenAfterAnswer = true
                else -> { _awakenedAt.value = System.currentTimeMillis(); beep(); retry = scope.launch { delay(300); retry = null; listenForRequest() } }
            }
        }, onEnd = { error ->
            if (_ears.value != Ears.INTERRUPT) return@listenContinuously
            _ears.value = Ears.OFF
            retry = scope.launch { delay(if (error == null) 250L else 1_500L); retry = null; resumeWaiting() }
        })
        if (!started) _ears.value = Ears.OFF
    }

    /** Starts (or keeps) waiting for the wake phrase when everything allows it; stops it otherwise. */
    private fun resumeWaiting() {
        if (_ears.value == Ears.REQUEST) return
        if (canInterrupt()) {
            if (_ears.value == Ears.WAKE) { input.cancel(); _ears.value = Ears.OFF }
            if (_ears.value != Ears.INTERRUPT) { retry?.cancel(); retry = null } // a pause of the wake waiting doesn't delay this
            listenForInterrupt()
            return
        }
        if (_ears.value == Ears.INTERRUPT) { input.cancel(); _ears.value = Ears.OFF }
        val allowed = foreground && _wakeWord.value && agent() != null && canListen() && !_asking.value && !voice.speaking.value
        if (!allowed) {
            retry?.cancel()
            if (_ears.value == Ears.WAKE) { input.cancel(); _ears.value = Ears.OFF }
            return
        }
        if (_ears.value == Ears.WAKE || retry?.isActive == true) return
        if (!checkWakeOnDevice()) return
        val quiet = quietUntil - System.currentTimeMillis()
        if (quiet > 0) { retry = scope.launch { delay(quiet); retry = null; resumeWaiting() }; return }
        _ears.value = Ears.WAKE
        // One long silent session where the phone can; otherwise one recognition after another.
        if (input.listenContinuously(onText = { texts, final ->
                val match = if (final && _ears.value == Ears.WAKE) WakePhrase.matchAny(texts, phraseKeys) else null
                if (match != null) { input.cancel(); _ears.value = Ears.OFF; failures = 0; woke(match.request) }
            }, onEnd = { error ->
                if (_ears.value != Ears.WAKE) return@listenContinuously
                _ears.value = Ears.OFF
                val quiet = error == null || error == SpeechRecognizer.ERROR_NO_MATCH || error == SpeechRecognizer.ERROR_SPEECH_TIMEOUT
                if (quiet) failures = 0 else failures++
                if (!input.silentWaiting()) log("attesa silenziosa non disponibile (errore $error): il riconoscimento si riavvia a ogni pausa")
                val pause = if (quiet) 250L else minOf(30_000L, 1_000L * failures)
                retry = scope.launch { delay(pause); retry = null; resumeWaiting() }
            })) return
        input.listen(wake = true, onPartial = {}) { attempt ->
            val results = attempt.results
            val error = attempt.error
            if (_ears.value != Ears.WAKE) return@listen
            _ears.value = Ears.OFF
            val match = WakePhrase.matchAny(results, phraseKeys)
            if (match != null) { failures = 0; woke(match.request); return@listen }
            val pause = when (error) {
                // Silence or other speech: listen again right away.
                null, SpeechRecognizer.ERROR_NO_MATCH, SpeechRecognizer.ERROR_SPEECH_TIMEOUT -> { failures = 0; 250L }
                SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS -> return@listen
                // ERROR_LANGUAGE_NOT_SUPPORTED/UNAVAILABLE, offline Italian missing: no online fallback, the waiting pauses (see checkWakeOnDevice).
                12, 13 -> { checkWakeOnDevice(); return@listen }
                SpeechRecognizer.ERROR_RECOGNIZER_BUSY, SpeechRecognizer.ERROR_CLIENT -> { input.destroyRecognizer(); failures++; minOf(30_000L, 1_000L * failures) }
                // Network, server, audio, too many requests: back off so a broken recognizer doesn't drain the battery.
                else -> { failures++; minOf(60_000L, 3_000L * failures) }
            }
            retry = scope.launch { delay(pause); retry = null; resumeWaiting() }
        }
    }

    /**
     * The wake phrase is heard only by the on-device recognizer. Without it (offline Italian missing, old Android) the
     * waiting pauses: the background service stops (its notification would say Aurora is listening) and the app shows
     * how to download the offline Italian. Never falls back to the online recognizer.
     */
    private fun checkWakeOnDevice(): Boolean {
        val now = input.wakeOnDevice()
        val before = _wakeOnDevice.value
        _wakeOnDevice.value = now
        if (now == VoiceInput.OnDeviceWake.READY) {
            if (before != now && appVisible && !backgroundListening && _wakeWord.value) onWakeWordChanged(true)
            return true
        }
        if (before != now) log(if (now == VoiceInput.OnDeviceWake.NO_ITALIAN) "attesa di «svegliati» in pausa: manca l'italiano offline del riconoscimento sul telefono"
            else "attesa di «svegliati» in pausa: questo telefono non ha il riconoscimento vocale sul dispositivo")
        retry?.cancel()
        _ears.value = Ears.OFF
        if (backgroundListening) onWakeWordChanged(false)
        return false
    }

    private fun woke(request: String) {
        _awakenedAt.value = System.currentTimeMillis()
        _wakeEvents.tryEmit(Unit)
        beep()
        if (request.isNotBlank()) submit(request, spokenRequest = true, followUp = false)
        else retry = scope.launch { delay(300); retry = null; listenForRequest() } // after the beep, not hearing it
    }

    private fun beep() {
        runCatching {
            val tone = ToneGenerator(AudioManager.STREAM_MUSIC, 70)
            tone.startTone(ToneGenerator.TONE_PROP_BEEP, 150)
            scope.launch { delay(400); tone.release() }
        }
    }

    // ------------------------------------------------------------------ other actions

    suspend fun stop(): Result<Unit> = runCatching { mute(); stopListening(); voice.stop(); client().jarvisStop(); Unit }
    suspend fun clear(): Result<Unit> = runCatching { client().jarvisClear(); Unit }
    suspend fun clearMemory(): Result<Unit> = runCatching { client().jarvisClearMemory(); Unit }

    suspend fun confirm(id: String, approve: Boolean): Result<Unit> = runCatching {
        _ui.update { u -> u.copy(confirmations = u.confirmations.filterNot { it.id == id }) }
        client().jarvisConfirm(id, approve); Unit
    }

    suspend fun settings(): Result<JsonObject> = runCatching { client().jarvisSettings() as JsonObject }
    suspend fun updateSettings(changes: JsonObject): Result<JsonObject> = runCatching { client().jarvisUpdateSettings(changes) as JsonObject }.also { refreshLater() }
    suspend fun test(): Result<JsonElement> = runCatching { client().jarvisTest() }
    /** The models the AI endpoint (or the backup) offers: (names, error). */
    suspend fun models(backup: Boolean = false): Pair<List<String>, String?> = runCatching { client().jarvisModels(backup) as? JsonObject }.fold({ o ->
        val names = (o?.get("models") as? kotlinx.serialization.json.JsonArray)?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }.orEmpty()
        names to (if (names.isEmpty()) (o?.get("error") as? JsonPrimitive)?.contentOrNull ?: "Nessun modello" else null)
    }, { emptyList<String>() to (it.message ?: "PC non raggiungibile") })

    /** The models of the user's ChatGPT account: (names, error). */
    suspend fun chatGptModels(): Pair<List<String>, String?> = runCatching { client().chatGptModels() as? JsonObject }.fold({ o ->
        val names = (o?.get("models") as? kotlinx.serialization.json.JsonArray)?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }.orEmpty()
        names to (if (names.isEmpty()) (o?.get("error") as? JsonPrimitive)?.contentOrNull ?: "Nessun modello" else null)
    }, { emptyList<String>() to (it.message ?: "PC non raggiungibile") })
    suspend fun chatGptStatus(): Result<JsonObject> = runCatching { client().chatGptStatus() as JsonObject }
    suspend fun chatGptLogin(): Result<JsonObject> = runCatching { client().chatGptLogin() as JsonObject }
    suspend fun chatGptLogout(): Result<JsonObject> = runCatching { client().chatGptLogout() as JsonObject }

    suspend fun spotifyStatus(): Result<JsonObject> = runCatching { client().spotifyStatus() as JsonObject }
    suspend fun spotifySetClientId(id: String): Result<JsonObject> = runCatching { client().spotifySetClientId(id) as JsonObject }
    suspend fun spotifyConnect(): Result<JsonObject> = runCatching { client().spotifyConnect() as JsonObject }
    suspend fun spotifyDisconnect(): Result<JsonObject> = runCatching { client().spotifyDisconnect() as JsonObject }
    suspend fun googleStatus(): Result<JsonObject> = runCatching { client().googleStatus() as JsonObject }
    suspend fun googleSetClient(id: String, secret: String?, access: String? = null): Result<JsonObject> = runCatching { client().googleSetClient(id, secret, access) as JsonObject }
    suspend fun googleConnect(): Result<JsonObject> = runCatching { client().googleConnect() as JsonObject }
    suspend fun googleDisconnect(): Result<JsonObject> = runCatching { client().googleDisconnect() as JsonObject }

    private fun refreshLater() { scope.launch { refresh() } }

    private companion object {
        const val NOT_FOR_ME = "Non sembrava per me. Di' «Aurora…» se volevi parlare con me."
    }
}
