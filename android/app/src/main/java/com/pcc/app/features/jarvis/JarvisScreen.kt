package com.pcc.app.features.jarvis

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
fun JarvisScreen(onBack: () -> Unit) {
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
    val speaking by c.jarvis.voice.speaking.collectAsStateWithLifecycle()
    var settingsOpen by rememberSaveable { mutableStateOf(false) }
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

    Box(Modifier.fillMaxSize().background(Brush.verticalGradient(listOf(Color(0xFF05030B), Color(0xFF0A0614), Color(0xFF020205))))) {
    Column(Modifier.fillMaxSize().imePadding()) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Indietro") }
            Column(Modifier.weight(1f)) {
                Text("AURORA", style = MaterialTheme.typography.titleLarge.copy(letterSpacing = 4.sp), color = Tokens.violetLight)
                Text(if (!connected) "PC non connesso" else ui.model?.let { "Sul tuo PC · $it" } ?: "Sul tuo PC",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            IconButton(onClick = { toggleWake() }) {
                Icon(if (wakeWord) Icons.Rounded.Hearing else Icons.Rounded.HearingDisabled,
                    if (wakeWord) "Non ascoltare \"Aurora, svegliati\"" else "Ascolta \"Aurora, svegliati\"", tint = if (wakeWord) Tokens.violet else LocalContentColor.current)
            }
            IconButton(onClick = { c.jarvis.voice.setSpeakReplies(!speak) }) {
                Icon(if (speak) Icons.AutoMirrored.Rounded.VolumeUp else Icons.AutoMirrored.Rounded.VolumeOff, if (speak) "Non leggere le risposte" else "Leggi le risposte ad alta voce")
            }
            IconButton(onClick = { historyOpen = true }) { Icon(Icons.Rounded.History, "Conversazione") }
            IconButton(onClick = { settingsOpen = true }, enabled = connected) { Icon(Icons.Rounded.Settings, "Impostazioni Aurora") }
        }

        // Center stage: the hologram, its state, and what Aurora says (or what she hears) right under it.
        BoxWithConstraints(Modifier.weight(1f).fillMaxWidth()) {
            val wide = maxWidth > maxHeight * 1.15f
            val holoSize = if (wide) minOf(maxHeight * 0.92f, maxWidth * 0.48f) else minOf(maxWidth * 0.92f, maxHeight * 0.56f)
            val hologram = @Composable {
                AuroraHologram(mode, level, Modifier.size(holoSize).clickable(
                    interactionSource = remember { MutableInteractionSource() }, indication = null,
                ) { if (speaking || mode == AuroraMode.STANDBY) mic() })
            }
            val panel = @Composable { m: Modifier ->
                Column(m, horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(mode.label().uppercase(), style = MaterialTheme.typography.labelMedium.copy(letterSpacing = 3.sp), color = mode.tint())
                    AnimatedVisibility(ui.action != null && ui.phase == JarvisPhase.EXECUTING, enter = fadeIn(), exit = fadeOut()) {
                        Text(ui.action?.let { JarvisReducer.describe(it.tool) } ?: "", style = MaterialTheme.typography.labelLarge, color = Tokens.cyan, modifier = Modifier.padding(top = 4.dp))
                    }
                    Spacer(Modifier.height(10.dp))
                    when {
                        !connected -> Notice("Collegati al PC per parlare con Aurora.")
                        ui.error != null && !listening && !speaking -> Notice(ui.error!!, action = "Impostazioni") { settingsOpen = true }
                        ui.loaded && !ui.configured -> Notice("Inserisci la chiave API gratuita di Google AI Studio (aistudio.google.com/apikey) per usare Gemini.", action = "Imposta") { settingsOpen = true }
                    }
                    when {
                        listening -> Text(heard ?: "Parla pure…", style = MaterialTheme.typography.titleMedium, color = Tokens.cyanLight.copy(alpha = if (heard == null) 0.6f else 1f),
                            textAlign = TextAlign.Center, modifier = Modifier.padding(horizontal = 16.dp))
                        speech != null -> AuroraSpokenText(speech, Modifier.fillMaxWidth().weight(1f, fill = false).padding(horizontal = 12.dp))
                        connected -> Text((if (wakeWord) "Di' \"Aurora, svegliati\", tocca Aurora o scrivi qui sotto." else "Tocca Aurora o scrivi qui sotto. Accendi l'orecchio in alto per svegliarla con \"Aurora, svegliati\".") +
                            "\nEsempio: \"Apri Chrome e cerca i migliori oscilloscopi USB\".",
                            style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center, modifier = Modifier.padding(16.dp))
                    }
                    if (speaking) Text("Tocca Aurora per interromperla", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.7f), modifier = Modifier.padding(top = 6.dp))
                }
            }
            if (wide) Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.weight(1f), contentAlignment = Alignment.Center) { hologram() }
                panel(Modifier.weight(1f).fillMaxHeight().padding(vertical = 24.dp, horizontal = 8.dp))
            } else Column(Modifier.fillMaxSize(), horizontalAlignment = Alignment.CenterHorizontally) {
                hologram()
                panel(Modifier.fillMaxWidth().weight(1f).padding(horizontal = Tokens.pad))
            }
        }

        // Controls: mic (listening on the phone) or stop, and a text field for typed requests.
        Row(Modifier.fillMaxWidth().padding(Tokens.pad), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedTextField(input, { input = it }, Modifier.weight(1f), placeholder = { Text("Scrivi ad Aurora…") }, singleLine = true, enabled = connected,
                shape = RoundedCornerShape(Tokens.radiusM),
                trailingIcon = { IconButton(onClick = { send() }, enabled = input.isNotBlank() && !sending) { Icon(Icons.AutoMirrored.Rounded.Send, "Invia") } })
            val busy = (ui.phase != JarvisPhase.STANDBY && ui.phase != JarvisPhase.ERROR) || speaking
            if (busy && !listening) FilledIconButton(onClick = { act { c.jarvis.stop() } }, modifier = Modifier.size(56.dp),
                colors = IconButtonDefaults.filledIconButtonColors(containerColor = Tokens.danger, contentColor = Color.White)) { Icon(Icons.Rounded.Stop, "Ferma Aurora") }
            else FilledIconButton(onClick = { mic() }, enabled = connected && !sending, modifier = Modifier.size(56.dp),
                colors = IconButtonDefaults.filledIconButtonColors(containerColor = if (listening) Tokens.cyan else Tokens.violet, contentColor = Color.White)) {
                Icon(if (connected && !listening) Icons.Rounded.Mic else Icons.Rounded.MicOff, if (listening) "Smetti di ascoltare" else "Parla con Aurora")
            }
        }
    }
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
            items(ui.lines.withIndex().toList(), key = { "line-${it.index}" }) { (_, line) -> Bubble(line) }
        }
        Spacer(Modifier.height(24.dp))
    }
    if (settingsOpen) JarvisSettingsSheet(onDismiss = { settingsOpen = false })
}

@Composable
private fun Bubble(line: JarvisLine) {
    val user = line.role == "user"
    Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), horizontalArrangement = if (user) Arrangement.End else Arrangement.Start) {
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

private fun AuroraMode.tint(): Color = when (this) {
    AuroraMode.LISTENING, AuroraMode.AWAKENING -> Tokens.cyanLight
    AuroraMode.ERROR -> Tokens.danger
    else -> Tokens.violetLight
}
