package com.pcc.app.features.jarvis

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.tween
import com.pcc.core.jarvis.Conversation
import android.Manifest
import android.app.Activity
import android.content.ActivityNotFoundException
import android.content.Intent
import android.speech.RecognizerIntent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.text.font.FontWeight
import com.pcc.app.ui.components.AuroraHeardText
import com.pcc.app.ui.components.AuroraMicButton
import com.pcc.app.ui.components.AuroraShimmerText
import com.pcc.app.ui.components.AuroraStatePill
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.heightIn
import androidx.compose.material.icons.rounded.History
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.unit.sp
import com.pcc.app.ui.components.AuroraHologram
import com.pcc.app.ui.components.AuroraMode
import com.pcc.app.ui.components.AuroraSpokenText
import kotlinx.coroutines.delay
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.ime
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.wrapContentWidth
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.automirrored.rounded.Send
import androidx.compose.material.icons.rounded.DeleteSweep
import androidx.compose.material.icons.rounded.Hearing
import androidx.compose.material.icons.rounded.Kitchen
import androidx.compose.material.icons.rounded.HearingDisabled
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material.icons.rounded.MicOff
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.automirrored.rounded.VolumeOff
import androidx.compose.material.icons.automirrored.rounded.VolumeUp
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.features.auroraos.PlanProposalCard
import com.pcc.core.commands.PlanProposal
import com.pcc.app.LocalSnackbar
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.jarvis.JarvisLine
import com.pcc.core.jarvis.JarvisPhase
import com.pcc.core.jarvis.JarvisReducer
import kotlinx.coroutines.launch

/**
 * Aurora: the assistant running on the PC, powered by Gemini. The screen is centred on her hologram
 * ([AuroraHologram]), driven by the real voice system: the phone's recognizer (listening, with the user's voice level),
 * the phone's TTS (speaking, with the level of her voice and the words as they are pronounced) and the PC's state
 * (thinking, executing). Tapping her while she talks interrupts her and listens. The conversation is in a sheet.
 *
 * Previously: The orb shows its state live (standby, listening,
 * thinking, executing, speaking, error); below are the action in progress and the conversation. The mic button listens
 * for a request with the phone's speech recognizer, the ear button turns "Aurora, svegliati" on or off (on by default,
 * also in the background through AuroraListenService),
 * and the answers can be read aloud by the phone. No audio is processed on the PC.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun JarvisScreen(onBack: () -> Unit, onSettings: () -> Unit = {}) {
    val c = LocalContainer.current
    val ui by c.jarvis.ui.collectAsStateWithLifecycle()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var input by rememberSaveable { mutableStateOf("") }
    val sending by c.jarvis.asking.collectAsStateWithLifecycle()
    val ears by c.jarvis.ears.collectAsStateWithLifecycle()
    val heard by c.jarvis.heard.collectAsStateWithLifecycle()
    val wakeWord by c.jarvis.wakeWord.collectAsStateWithLifecycle()
    val wakeOnDevice by c.jarvis.wakeOnDevice.collectAsStateWithLifecycle()
    var offlineHelp by rememberSaveable { mutableStateOf(false) }
    val speaking by c.jarvis.voice.speaking.collectAsStateWithLifecycle()
    val speak by c.jarvis.voice.speakReplies.collectAsStateWithLifecycle()
    val connected = connection == ConnectionState.CONNECTED
    LaunchedEffect(connected) { if (connected) c.jarvis.refresh() }
    LaunchedEffect(Unit) { c.jarvis.notices.collect { snackbar.showSnackbar(it) } }
    fun send(spoken: String? = null) {
        val text = (spoken ?: input).trim()
        if (text.isEmpty() || sending) return
        if (spoken == null) input = ""
        c.jarvis.submit(text)
    }
    fun act(block: suspend () -> Result<Unit>) = scope.launch { block().onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Operazione non riuscita")) } }
    // Fallback without the microphone permission: the system's speech dialog.
    val dictation = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        val heard = result.data?.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)?.firstOrNull()
        if (result.resultCode == Activity.RESULT_OK && !heard.isNullOrBlank()) send(heard)
    }
    fun listen() {
        val intent = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE, "it-IT")
            .putExtra(RecognizerIntent.EXTRA_PROMPT, "Parla con Aurora")
        c.jarvis.voice.stop()
        try { dictation.launch(intent) } catch (_: ActivityNotFoundException) { scope.launch { snackbar.showSnackbar("Riconoscimento vocale non disponibile su questo telefono") } }
    }
    // In-app listening needs the microphone permission: asked the first time the mic or the wake word is used.
    var afterPermission by remember { mutableStateOf<String?>(null) }
    val micPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        val what = afterPermission
        afterPermission = null
        when {
            what == "wake" && granted -> c.jarvis.setWakeWord(true)
            what == "wake" -> scope.launch { snackbar.showSnackbar("Senza il permesso del microfono Aurora non può sentire \"Aurora, svegliati\"") }
            granted && c.jarvis.canListen() -> c.jarvis.listenNow()
            else -> listen()
        }
    }
    fun mic() {
        when {
            ears == JarvisController.Ears.REQUEST -> c.jarvis.stopListening()
            c.jarvis.canListen() -> c.jarvis.listenNow()
            !c.jarvis.hasMicPermission() -> { afterPermission = "mic"; micPermission.launch(Manifest.permission.RECORD_AUDIO) }
            else -> listen()
        }
    }
    fun toggleWake() {
        when {
            wakeWord -> c.jarvis.setWakeWord(false)
            c.jarvis.hasMicPermission() -> c.jarvis.setWakeWord(true)
            else -> { afterPermission = "wake"; micPermission.launch(Manifest.permission.RECORD_AUDIO) }
        }
    }

    // Hologram state from the real system: phone listening/speaking, PC thinking/executing, wake moment.
    val awakenedAt by c.jarvis.awakenedAt.collectAsStateWithLifecycle()
    var awakening by remember { mutableStateOf(false) }
    LaunchedEffect(awakenedAt) {
        if (awakenedAt > 0 && System.currentTimeMillis() - awakenedAt < 1500) { awakening = true; delay(1100); awakening = false }
    }
    val listening = ears == JarvisController.Ears.REQUEST
    val followUp by c.jarvis.followUp.collectAsStateWithLifecycle()
    val mode = when {
        ui.phase == JarvisPhase.ERROR && !listening && !speaking -> AuroraMode.ERROR
        awakening -> AuroraMode.AWAKENING
        listening -> AuroraMode.LISTENING
        speaking -> AuroraMode.SPEAKING
        sending || ui.phase == JarvisPhase.THINKING || ui.phase == JarvisPhase.EXECUTING -> AuroraMode.THINKING
        else -> AuroraMode.STANDBY
    }
    val currentMode by rememberUpdatedState(mode)
    val level: () -> Float = remember {
        { when (currentMode) { AuroraMode.LISTENING -> c.jarvis.micLevel.value; AuroraMode.SPEAKING -> c.jarvis.voice.level.value; else -> 0f } }
    }
    val speech by c.jarvis.voice.speech.collectAsStateWithLifecycle()
    var historyOpen by rememberSaveable { mutableStateOf(false) }
    // Fridge scanner: the fridge button at the top or «scansiona una confezione» (said in the last minute).
    var scanOpen by rememberSaveable { mutableStateOf(false) }
    val scanAsked by c.jarvis.scanRequested.collectAsStateWithLifecycle()
    LaunchedEffect(scanAsked) {
        if (scanAsked > 0 && System.currentTimeMillis() - scanAsked < 60_000 && connected) scanOpen = true
        if (scanAsked > 0) c.jarvis.scanHandled()
    }

    // Night sky: a faint aurora glow from the top, deep dark below.
    Box(Modifier.fillMaxSize().background(Color(0xFF06050B)).drawBehind {
        drawRect(Brush.radialGradient(listOf(Color(0x474C3AD6), Color(0x0F22D3EE), Color.Transparent), Offset(size.width / 2f, 0f), size.maxDimension * 0.6f))
        drawRect(Brush.radialGradient(listOf(Color(0x1A7C5CFF), Color.Transparent), Offset(size.width / 2f, size.height), size.maxDimension * 0.45f))
    }) {
    Column(Modifier.fillMaxSize().imePadding()) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Indietro", tint = MaterialTheme.colorScheme.onSurfaceVariant) }
            Column(Modifier.weight(1f)) {
                Text("AURORA", style = MaterialTheme.typography.titleLarge.copy(letterSpacing = 5.sp, fontWeight = FontWeight.SemiBold), color = Color(0xFFECE8FF))
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Box(Modifier.size(6.dp).clip(CircleShape).background(if (connected) Color(0xFF2DD4BF) else Tokens.muted))
                    Spacer(Modifier.width(6.dp))
                    Text(if (!connected) "PC non connesso" else ui.model?.let { "Sul tuo PC · $it" } ?: "Sul tuo PC",
                        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
            IconButton(onClick = { toggleWake() }, colors = IconButtonDefaults.iconButtonColors(containerColor = if (wakeWord) Color(0x297C5CFF) else Color.Transparent)) {
                Icon(if (wakeWord) Icons.Rounded.Hearing else Icons.Rounded.HearingDisabled,
                    if (wakeWord) "Non ascoltare \"Aurora, svegliati\"" else "Ascolta \"Aurora, svegliati\"", tint = if (wakeWord) Color(0xFFC4B5FD) else MaterialTheme.colorScheme.onSurfaceVariant)
            }
            IconButton(onClick = { c.jarvis.voice.setSpeakReplies(!speak) }) {
                Icon(if (speak) Icons.AutoMirrored.Rounded.VolumeUp else Icons.AutoMirrored.Rounded.VolumeOff, if (speak) "Non leggere le risposte" else "Leggi le risposte ad alta voce",
                    tint = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            IconButton(onClick = { scanOpen = true }, enabled = connected) {
                Icon(Icons.Rounded.Kitchen, "Scansiona una confezione per il frigo", tint = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            IconButton(onClick = { historyOpen = true }) { Icon(Icons.Rounded.History, "Conversazione", tint = MaterialTheme.colorScheme.onSurfaceVariant) }
            IconButton(onClick = onSettings) { Icon(Icons.Rounded.Settings, "Impostazioni Aurora") }
        }

        // Center stage. Phone: hologram, state and words in a column, controls at the bottom. Tablet or a wide window:
        // hologram on the left, words and controls on the right. A big window also shows the conversation on the side.
        BoxWithConstraints(Modifier.weight(1f).fillMaxWidth()) {
            // Shape decided on the height WITHOUT the keyboard: with it, a phone held upright looked "wide", the layout
            // switched to side by side, the text field was rebuilt and lost focus, the keyboard closed and the screen
            // went back again (4.2.2: "la chat si chiude subito quando scrivo").
            val keyboard = with(LocalDensity.current) { WindowInsets.ime.getBottom(this).toDp() }
            val wide = maxWidth > (maxHeight + keyboard) * 1.15f
            val big = wide && maxWidth >= 1000.dp
            val stageWidth = if (big) maxWidth - 300.dp else maxWidth
            val holoSize = if (wide) minOf(maxHeight * 0.9f, stageWidth * 0.5f) else minOf(maxWidth * 0.92f, maxHeight * 0.52f)
            val textSize = if (wide) 24.sp else 20.sp
            val hologram = @Composable {
                AuroraHologram(mode, level, Modifier.size(holoSize).clickable(
                    interactionSource = remember { MutableInteractionSource() }, indication = null,
                ) { if (speaking || mode == AuroraMode.STANDBY) mic() })
            }
            val panel = @Composable { m: Modifier ->
                Column(m, horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = if (wide) Arrangement.Center else Arrangement.Top) {
                    AuroraStatePill(mode, if (listening && followUp) "Ti ascolto ancora" else mode.label())
                    AnimatedVisibility(ui.action != null && ui.phase == JarvisPhase.EXECUTING, enter = fadeIn(), exit = fadeOut()) {
                        Box(Modifier.padding(top = 12.dp).clip(RoundedCornerShape(14.dp)).background(Color(0xB3141419))
                            .border(1.dp, Color(0xFF2E2E38), RoundedCornerShape(14.dp)).padding(horizontal = 14.dp, vertical = 10.dp)) {
                            AuroraShimmerText(ui.action?.let { JarvisReducer.describe(it.tool) } ?: "")
                        }
                    }
                    Spacer(Modifier.height(14.dp))
                    when {
                        !connected -> Notice("Collegati al PC per parlare con Aurora.")
                        ui.error != null && !listening && !speaking -> Notice(ui.error!!, action = "Impostazioni") { onSettings() }
                        ui.loaded && !ui.configured -> Notice("Inserisci la chiave API gratuita di Google AI Studio (aistudio.google.com/apikey) per usare Gemini.", action = "Imposta") { onSettings() }
                    }
                    // Privacy: the wake phrase is heard only on the phone; without the offline Italian the waiting pauses.
                    if (wakeWord && !listening) when (wakeOnDevice) {
                        VoiceInput.OnDeviceWake.NO_ITALIAN -> Notice("«Aurora, svegliati» è in pausa: ascolto solo sul telefono, senza server esterni, e manca l'italiano offline.", action = "Scarica") {
                            if (!c.jarvis.downloadOfflineItalian()) offlineHelp = true
                        }
                        VoiceInput.OnDeviceWake.UNSUPPORTED -> Notice("«Aurora, svegliati» è spento: questo telefono non riconosce la voce senza server esterni. Usa il microfono o scrivi.", action = "Perché") { offlineHelp = true }
                        VoiceInput.OnDeviceWake.READY -> {}
                    }
                    // Above the words she is saying: who wrote them. Only once the answer is complete (its line is the last one).
                    if (!listening && speech != null) ui.lines.lastOrNull()?.takeIf { it.role == "assistant" }?.usage?.label?.let {
                        UsageLabel(it, Modifier.padding(bottom = 8.dp))
                    }
                    // The codes just found stay on screen (also while she says them), to be read and copied.
                    val found = ui.lines.lastOrNull()?.deals
                    val plan = ui.lines.lastOrNull()?.plan
                    when {
                        // A proposal waits on screen with its buttons, also while she reads it aloud or listens for "vai".
                        !big && plan != null && (!listening || heard.isNullOrBlank()) -> Column(Modifier.fillMaxWidth().weight(1f, fill = false).verticalScroll(rememberScrollState())) {
                            ChatPlanCard(plan, active = true) { input = CHANGE_PLAN }
                        }
                        !big && !listening && found != null -> Column(Modifier.fillMaxWidth().weight(1f, fill = false).verticalScroll(rememberScrollState())) {
                            DealCards(found)
                        }
                        listening -> Column(horizontalAlignment = Alignment.CenterHorizontally) {
                            AuroraHeardText(heard, Modifier.padding(horizontal = 16.dp), fontSize = textSize)
                            if (followUp) FollowUpHint()
                        }
                        speech != null -> AuroraSpokenText(speech, Modifier.fillMaxWidth().weight(1f, fill = false).padding(horizontal = 12.dp), fontSize = textSize)
                        connected -> Column(horizontalAlignment = Alignment.CenterHorizontally) {
                            Text(if (wakeWord) "Di' «Aurora, accendi la luce», tocca Aurora o scrivi qui sotto." else "Tocca Aurora o scrivi qui sotto. Accendi l'orecchio in alto per chiamarla dicendo «Aurora».",
                                style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center, modifier = Modifier.padding(horizontal = 16.dp))
                            if (!ui.loaded || ui.configured) {
                                Spacer(Modifier.height(14.dp))
                                Suggestions(enabled = !sending) { send(it) }
                            }
                        }
                    }
                    if (speaking) Text(if (wakeWord && wakeOnDevice == VoiceInput.OnDeviceWake.READY && c.jarvis.interruptsByVoice()) "Di' «basta» o «Aurora», oppure toccala, per fermarla" else "Tocca Aurora per interromperla", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.7f), modifier = Modifier.padding(top = 8.dp))
                }
            }
            // Controls: a capsule text field for typed requests and the mic (or stop) button.
            val controls = @Composable {
                Row(Modifier.fillMaxWidth().padding(start = Tokens.pad, end = Tokens.pad, top = 8.dp, bottom = Tokens.pad), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedTextField(input, { input = it }, Modifier.weight(1f), placeholder = { Text("Scrivi ad Aurora…") }, singleLine = true, enabled = connected,
                        shape = RoundedCornerShape(50),
                        colors = OutlinedTextFieldDefaults.colors(
                            focusedContainerColor = Color(0xBF141419), unfocusedContainerColor = Color(0xBF141419), disabledContainerColor = Color(0x80141419),
                            unfocusedBorderColor = Color(0xFF34323F), focusedBorderColor = Color(0xFF8B5CF6)),
                        trailingIcon = { IconButton(onClick = { send() }, enabled = input.isNotBlank() && !sending) { Icon(Icons.AutoMirrored.Rounded.Send, "Invia") } })
                    val busy = (ui.phase != JarvisPhase.STANDBY && ui.phase != JarvisPhase.ERROR) || speaking
                    AuroraMicButton(listening = listening, busy = busy && !listening, enabled = if (busy && !listening) true else connected && !sending,
                        onClick = { if (busy && !listening) act { c.jarvis.stop() } else mic() })
                }
            }
            if (wide) Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.weight(1.1f).fillMaxHeight(), contentAlignment = Alignment.Center) { hologram() }
                Column(Modifier.weight(1f).fillMaxHeight().padding(top = 24.dp)) {
                    panel(Modifier.fillMaxWidth().weight(1f).padding(horizontal = 8.dp))
                    controls()
                }
                if (big) Conversation(ui.lines, Modifier.width(300.dp).fillMaxHeight()) { input = CHANGE_PLAN }
            } else Column(Modifier.fillMaxSize(), horizontalAlignment = Alignment.CenterHorizontally) {
                hologram()
                panel(Modifier.fillMaxWidth().weight(1f).padding(horizontal = Tokens.pad))
                controls()
            }
        }
    }
    }
    if (scanOpen) com.pcc.app.features.auroraos.FridgeScanDialog { notice ->
        scanOpen = false
        notice?.let { scope.launch { snackbar.showSnackbar(it) } }
    }
    if (historyOpen) ModalBottomSheet(onDismissRequest = { historyOpen = false }) {
        Row(Modifier.fillMaxWidth().padding(horizontal = Tokens.pad), verticalAlignment = Alignment.CenterVertically) {
            Text("Conversazione", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
            TextButton(onClick = { act { c.jarvis.clear() } }, enabled = connected) { Icon(Icons.Rounded.DeleteSweep, null); Spacer(Modifier.width(6.dp)); Text("Cancella") }
        }
        val list = rememberLazyListState()
        LaunchedEffect(ui.lines.size) { if (ui.lines.isNotEmpty()) list.scrollToItem(ui.lines.size - 1) }
        LazyColumn(Modifier.fillMaxWidth().heightIn(max = 520.dp), state = list,
            contentPadding = androidx.compose.foundation.layout.PaddingValues(horizontal = Tokens.pad, vertical = 8.dp)) {
            if (ui.lines.isEmpty()) item { Text("Ancora nessun messaggio.", color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(16.dp)) }
            items(ui.lines.withIndex().toList(), key = { "line-${it.index}" }) { (i, line) ->
                Bubble(line, last = i == ui.lines.lastIndex) { input = CHANGE_PLAN; historyOpen = false }
            }
        }
        Spacer(Modifier.height(24.dp))
    }
    if (offlineHelp) OfflineItalianHelp(wakeOnDevice == VoiceInput.OnDeviceWake.UNSUPPORTED) { offlineHelp = false }
}

@Composable
private fun Bubble(line: JarvisLine, last: Boolean = false, onChangePlan: () -> Unit = {}) {
    val user = line.role == "user"
    line.plan?.let { proposal ->
        Column {
            Bubble(line.copy(plan = null))
            ChatPlanCard(proposal, active = last, onChange = onChangePlan)
        }
        return
    }
    line.deals?.let { found ->
        Column {
            Bubble(line.copy(deals = null))
            DealCards(found, Modifier.padding(vertical = 4.dp))
        }
        return
    }
    Column(Modifier.fillMaxWidth().padding(vertical = 4.dp), horizontalAlignment = if (user) Alignment.End else Alignment.Start) {
        if (!user) line.usage?.label?.let { UsageLabel(it, Modifier.padding(start = 14.dp, bottom = 3.dp)) }
        Box(
            Modifier.fillMaxWidth(0.85f).wrapContentWidth(if (user) Alignment.End else Alignment.Start)
                .clip(RoundedCornerShape(18.dp))
                .background(if (user) Brush.linearGradient(listOf(Tokens.violet, Tokens.violetLight)) else Brush.linearGradient(listOf(MaterialTheme.colorScheme.surfaceContainerHigh, MaterialTheme.colorScheme.surfaceContainerHigh)))
                .padding(horizontal = 14.dp, vertical = 10.dp),
        ) {
            Text(line.text, style = MaterialTheme.typography.bodyMedium, color = if (user) Color.White else MaterialTheme.colorScheme.onSurface)
        }
    }
}

private const val CHANGE_PLAN = "Cambia il piano: "

/** The plan Aurora proposes, under her answer: "Vai" from here works like saying it, with no AI. */
@Composable
private fun ChatPlanCard(proposal: PlanProposal, active: Boolean, onChange: () -> Unit) {
    val c = LocalContainer.current
    val state by c.plans.state.collectAsStateWithLifecycle()
    PlanProposalCard(proposal, state.busy, state.answered[proposal.id], active,
        onConfirm = { c.scope.launch { c.plans.confirm(proposal.id) } }, onChange = onChange,
        onCancel = { c.scope.launch { c.plans.cancel(proposal.id) } }, modifier = Modifier.padding(vertical = 4.dp))
    state.error?.takeIf { active }?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = Tokens.warn) }
}

/** The small line above an answer: model and tokens. */
@Composable
private fun UsageLabel(text: String, modifier: Modifier = Modifier) {
    Text(text, modifier = modifier, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.75f))
}

@Composable
private fun OfflineItalianHelp(unsupported: Boolean, onClose: () -> Unit) {
    AlertDialog(onDismissRequest = onClose, confirmButton = { TextButton(onClick = onClose) { Text("OK") } },
        title = { Text("Ascolto solo sul telefono") },
        text = {
            Text(if (unsupported)
                "Mentre aspetta «Aurora, svegliati» l'app usa solo il riconoscimento vocale sul dispositivo, così quello che dici prima non va a nessun server. " +
                    "Questo telefono non lo ha (serve Android 12 o successivo con il riconoscimento sul dispositivo): l'attesa resta spenta. Puoi sempre usare il microfono o scrivere."
            else
                "Mentre aspetta «Aurora, svegliati» l'app usa solo il riconoscimento vocale sul dispositivo, così quello che dici prima non va a nessun server. Manca l'italiano offline:\n\n" +
                    "1. Impostazioni di Android → Sistema → Lingue → Riconoscimento vocale sul dispositivo (o Riconoscimento vocale offline) → aggiungi Italiano.\n" +
                    "2. Se non c'è: app Google → foto profilo → Impostazioni → Voce → Riconoscimento vocale offline → Tutte → Italiano.\n" +
                    "3. Finito il download riapri PC Control Center: l'attesa riparte da sola.")
        })
}

@Composable
private fun Notice(text: String, action: String? = null, onAction: () -> Unit = {}) {
    GlassCard(Modifier.fillMaxWidth().padding(vertical = 4.dp), tint = Tokens.violet) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(8.dp).clip(CircleShape).background(Tokens.warn))
            Spacer(Modifier.width(10.dp))
            Text(text, style = MaterialTheme.typography.bodySmall, modifier = Modifier.weight(1f), maxLines = 4, overflow = TextOverflow.Ellipsis)
            if (action != null) TextButton(onClick = onAction) { Text(action) }
        }
    }
}

private fun AuroraMode.label(): String = when (this) {
    AuroraMode.STANDBY -> "In attesa"
    AuroraMode.AWAKENING -> "Mi sto attivando"
    AuroraMode.LISTENING -> "Ti ascolto"
    AuroraMode.THINKING -> "Sto elaborando"
    AuroraMode.SPEAKING -> "Sto parlando"
    AuroraMode.ERROR -> "Si è verificato un problema"
}

/** Under "Ti ascolto ancora": how long the microphone stays open, and how to close it. */
@Composable
private fun FollowUpHint() {
    val left = remember { Animatable(1f) }
    LaunchedEffect(Unit) { left.animateTo(0f, tween(Conversation.FOLLOW_UP_MS.toInt(), easing = LinearEasing)) }
    Column(horizontalAlignment = Alignment.CenterHorizontally) {
        Text("Parla pure, senza chiamarla. Di' «basta» per chiudere.", style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center, modifier = Modifier.padding(top = 12.dp))
        Box(Modifier.padding(top = 14.dp).width(220.dp).height(4.dp).clip(RoundedCornerShape(50)).background(Color(0xFF1F2A33)), contentAlignment = Alignment.Center) {
            Box(Modifier.fillMaxWidth(left.value).height(4.dp).background(Tokens.cyan))
        }
    }
}

/** Quick requests under the hologram while Aurora waits: one tap sends them. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun Suggestions(enabled: Boolean, onPick: (String) -> Unit) {
    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        listOf("Che abbiamo oggi?", "Che tempo fa?", "Metti musica rilassante").forEach { text ->
            Box(Modifier.clip(RoundedCornerShape(50)).background(Color(0x147C5CFF)).border(1.dp, Color(0x47A78BFA), RoundedCornerShape(50))
                .clickable(enabled = enabled) { onPick(text) }.padding(horizontal = 14.dp, vertical = 10.dp)) {
                Text(text, style = MaterialTheme.typography.bodyMedium, color = Color(0xFFD6CCFF))
            }
        }
    }
}

/** The conversation beside Aurora in a big window, newest at the bottom. */
@Composable
private fun Conversation(lines: List<JarvisLine>, modifier: Modifier = Modifier, onChangePlan: () -> Unit = {}) {
    val list = rememberLazyListState()
    LaunchedEffect(lines.size) { if (lines.isNotEmpty()) list.scrollToItem(lines.size - 1) }
    Column(modifier.background(Color(0x990C0B12)).drawBehind { drawLine(Color(0xFF23222C), Offset(0f, 0f), Offset(0f, size.height), 1.dp.toPx()) }.padding(horizontal = 14.dp, vertical = 16.dp)) {
        Text("CONVERSAZIONE", style = MaterialTheme.typography.labelMedium.copy(letterSpacing = 2.4.sp), color = MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.height(10.dp))
        if (lines.isEmpty()) Text("Ancora nessun messaggio.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        LazyColumn(Modifier.fillMaxWidth().weight(1f), state = list) {
            items(lines.withIndex().toList(), key = { "side-${it.index}" }) { (i, line) -> Bubble(line, last = i == lines.lastIndex, onChangePlan = onChangePlan) }
        }
    }
}
