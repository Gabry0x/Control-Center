package com.pcc.app.features.jarvis

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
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
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material.icons.rounded.MicOff
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material.icons.rounded.Stop
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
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
import com.pcc.app.ui.components.StatusPill
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.jarvis.JarvisLine
import com.pcc.core.jarvis.JarvisPhase
import com.pcc.core.jarvis.JarvisReducer
import kotlinx.coroutines.launch

/**
 * JARVIS: the assistant running on the PC. The orb shows its state live (standby, listening, thinking, executing,
 * speaking, error); below are what you said, its answer, the action in progress and the conversation. The mic button
 * makes the PC listen now; the field sends a typed request.
 */
@Composable
fun JarvisScreen(onBack: () -> Unit) {
    val c = LocalContainer.current
    val ui by c.jarvis.ui.collectAsStateWithLifecycle()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var input by rememberSaveable { mutableStateOf("") }
    var sending by remember { mutableStateOf(false) }
    var settingsOpen by rememberSaveable { mutableStateOf(false) }
    val connected = connection == ConnectionState.CONNECTED
    LaunchedEffect(connected) { if (connected) c.jarvis.refresh() }

    fun send() {
        val text = input.trim()
        if (text.isEmpty() || sending) return
        input = ""
        sending = true
        scope.launch {
            c.jarvis.ask(text).onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "JARVIS non ha risposto")) }
            sending = false
        }
    }
    fun act(block: suspend () -> Result<Unit>) = scope.launch { block().onFailure { snackbar.showSnackbar("✗ " + (it.message ?: "Operazione non riuscita")) } }

    Column(Modifier.fillMaxSize().imePadding()) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Indietro") }
            Column(Modifier.weight(1f)) {
                Text("JARVIS", style = MaterialTheme.typography.titleLarge)
                Text(if (connected) "Sul tuo PC" else "PC non connesso", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            IconButton(onClick = { act { c.jarvis.clear() } }, enabled = connected) { Icon(Icons.Rounded.DeleteSweep, "Cancella la conversazione") }
            IconButton(onClick = { settingsOpen = true }, enabled = connected) { Icon(Icons.Rounded.Settings, "Impostazioni JARVIS") }
        }

        val list = rememberLazyListState()
        LaunchedEffect(ui.lines.size) { if (ui.lines.isNotEmpty()) list.animateScrollToItem((list.layoutInfo.totalItemsCount - 1).coerceAtLeast(0)) }
        LazyColumn(Modifier.weight(1f).fillMaxWidth(), state = list, horizontalAlignment = Alignment.CenterHorizontally,
            contentPadding = androidx.compose.foundation.layout.PaddingValues(horizontal = Tokens.pad, vertical = 8.dp)) {
            item(key = "orb") {
                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    JarvisOrb(ui.phase)
                    Spacer(Modifier.height(8.dp))
                    StatusPill(ui.phase.label(), ui.phase.color())
                    AnimatedVisibility(ui.action != null && ui.phase == JarvisPhase.EXECUTING, enter = fadeIn(), exit = fadeOut()) {
                        Text(ui.action?.let { JarvisReducer.describe(it.tool) } ?: "", style = MaterialTheme.typography.labelLarge, color = Tokens.cyan, modifier = Modifier.padding(top = 6.dp))
                    }
                    Spacer(Modifier.height(16.dp))
                }
            }
            if (!connected) item(key = "offline") { Notice("Collegati al PC per parlare con JARVIS.") }
            else if (ui.error != null) item(key = "error") {
                Notice(ui.error!!, action = "Impostazioni") { settingsOpen = true }
            }
            if (connected && !ui.voiceAvailable && ui.loaded && ui.voiceStatus != null) item(key = "voice") {
                Notice("Voce non attiva: ${ui.voiceStatus}")
            }
            if (ui.lines.isEmpty() && connected) item(key = "hint") {
                Text("Di' \"Jarvis, wake up\" vicino al PC, premi il microfono o scrivi qui sotto.\nEsempio: \"Apri Chrome e cerca i migliori oscilloscopi USB\".",
                    style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center, modifier = Modifier.padding(16.dp))
            }
            items(ui.lines.withIndex().toList(), key = { "line-${it.index}" }) { (_, line) -> Bubble(line) }
            item(key = "end") { Spacer(Modifier.height(8.dp)) }
        }

        // Controls: mic (the PC listens now), stop, and a text field for typed requests.
        Row(Modifier.fillMaxWidth().padding(Tokens.pad), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedTextField(input, { input = it }, Modifier.weight(1f), placeholder = { Text("Scrivi a JARVIS…") }, singleLine = true, enabled = connected,
                shape = RoundedCornerShape(Tokens.radiusM),
                trailingIcon = { IconButton(onClick = { send() }, enabled = input.isNotBlank() && !sending) { Icon(Icons.AutoMirrored.Rounded.Send, "Invia") } })
            val busy = ui.phase != JarvisPhase.STANDBY && ui.phase != JarvisPhase.ERROR
            if (busy) FilledIconButton(onClick = { act { c.jarvis.stop() } }, modifier = Modifier.size(56.dp),
                colors = IconButtonDefaults.filledIconButtonColors(containerColor = Tokens.danger, contentColor = Color.White)) { Icon(Icons.Rounded.Stop, "Ferma JARVIS") }
            else FilledIconButton(onClick = { act { c.jarvis.listen() } }, enabled = connected && ui.voiceAvailable, modifier = Modifier.size(56.dp),
                colors = IconButtonDefaults.filledIconButtonColors(containerColor = Tokens.violet, contentColor = Color.White)) {
                Icon(if (ui.voiceAvailable) Icons.Rounded.Mic else Icons.Rounded.MicOff, "Ascolta ora sul PC")
            }
        }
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
