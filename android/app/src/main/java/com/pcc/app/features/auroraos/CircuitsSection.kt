package com.pcc.app.features.auroraos

import android.view.ViewGroup
import android.webkit.WebView
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Button
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.commands.CircuitEntry
import com.pcc.core.commands.CircuitPage
import com.pcc.core.commands.CircuitStep
import com.pcc.core.commands.CircuitsController
import kotlinx.coroutines.launch

/**
 * Circuiti in the Aurora OS tab: the circuits Aurora designed on the PC. A tap opens the drawing, what the simulation
 * showed, the shopping list and the breadboard steps, to keep next to you while you build.
 */
@Composable
fun CircuitsSection(online: Boolean) {
    val cc = LocalContainer.current.circuits
    val state by cc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left

    LaunchedEffect(online) { if (online) cc.load() }
    var renaming by remember { mutableStateOf<CircuitEntry?>(null) }

    if (!online) {
        Text(CircuitsController.NO_PC + ".", color = MaterialTheme.colorScheme.onSurfaceVariant)
        return
    }
    if (state.loaded && (state.items.isNotEmpty() || state.query.isNotEmpty()))
        OutlinedTextField(state.query, { scope.launch { cc.search(it) } }, Modifier.fillMaxWidth(), singleLine = true,
            leadingIcon = { Icon(Icons.Rounded.Search, null) }, placeholder = { Text("Cerca per nome o per cosa fa") })
    if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth())
    state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
    if (state.loaded && state.items.isEmpty())
        Text(if (state.query.isEmpty()) "Nessun circuito ancora. Chiedi ad Aurora «progettami un semaforo con Arduino»." else "Nessun circuito con queste parole.",
            color = MaterialTheme.colorScheme.onSurfaceVariant)
    state.items.forEach { item ->
        PccCard(Modifier.fillMaxWidth().clickable(enabled = !state.busy) { scope.launch { cc.open(item.id) } }) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text(item.name, style = MaterialTheme.typography.titleMedium)
                    val color = if (item.total > 0 && item.passed == item.total) Tokens.ok else Tokens.warn
                    Text("${item.created.take(10)} · ${item.outcome}", color = color, style = MaterialTheme.typography.bodySmall)
                }
                IconButton(onClick = { renaming = item }) { Icon(Icons.Rounded.Edit, "Rinomina ${item.name}") }
            }
        }
    }
    renaming?.let { item ->
        RenameDialog(item.name, onDismiss = { renaming = null }) { name ->
            renaming = null
            scope.launch { cc.rename(item.id, name) }
        }
    }
    state.open?.takeIf { !state.preview }?.let { OpenCircuit(it) }
}

@Composable
private fun RenameDialog(old: String, onDismiss: () -> Unit, onRename: (String) -> Unit) {
    var name by remember { mutableStateOf(old) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Rinomina il circuito") },
        text = { OutlinedTextField(name, { name = it.take(50) }, singleLine = true, label = { Text("Nome") }) },
        confirmButton = { TextButton(enabled = name.isNotBlank() && name != old, onClick = { onRename(name) }) { Text("Rinomina") } },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Annulla") } },
    )
}

/** The circuit Aurora has just made or opened, over whatever screen is open. */
@Composable
fun CircuitPreview() {
    val state by LocalContainer.current.circuits.state.collectAsStateWithLifecycle()
    state.open?.takeIf { state.preview }?.let { OpenCircuit(it) }
}

/** The drawing with what to change and the way to the trainer, or the trainer itself. */
@Composable
private fun OpenCircuit(page: CircuitPage) {
    val container = LocalContainer.current
    val cc = container.circuits
    val state by cc.state.collectAsStateWithLifecycle()
    val asking by container.jarvis.asking.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    val steps = state.steps
    if (steps != null) {
        val voice = container.jarvis.voice
        val speaks by voice.speakReplies.collectAsStateWithLifecycle()
        val step = steps[state.at.coerceIn(0, steps.lastIndex)]
        MountDialog(page, step, state.at, steps.size, speaks,
            onStep = { voice.stop(); cc.step(it) }, onSay = { voice.speak(step.text) }, onClose = { voice.stop(); cc.leaveMount() })
        return
    }
    CircuitDialog(page, cc::close) {
        var change by remember(page.id) { mutableStateOf("") }
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
            OutlinedTextField(change, { change = it }, Modifier.fillMaxWidth(), label = { Text("Cosa vuoi cambiare?") }, maxLines = 3)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(enabled = !state.busy, onClick = { scope.launch { cc.mount() } }) { Text("Montiamolo") }
                // While Aurora is still finishing her answer a new request would be lost.
                OutlinedButton(enabled = change.isNotBlank() && !asking, onClick = {
                    container.jarvis.submit("Modifica il circuito «${page.name}»: ${change.trim()}")
                    cc.close()
                }) { Text("Cambia") }
            }
        }
    }
}

/** One step of the trainer at a time, with the drawing under it. */
@Composable
private fun MountDialog(
    page: CircuitPage, step: CircuitStep, at: Int, total: Int, speaks: Boolean,
    onStep: (Int) -> Unit, onSay: () -> Unit, onClose: () -> Unit,
) {
    val schema = remember(page) { page.schema() }
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Surface(Modifier.fillMaxSize()) {
            Column(Modifier.padding(horizontal = 16.dp).padding(bottom = 12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                    Text("Montiamolo", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
                    IconButton(onClick = onClose) { Icon(Icons.Rounded.Close, "Chiudi il montaggio") }
                }
                LinearProgressIndicator(progress = { (at + 1f) / total }, modifier = Modifier.fillMaxWidth())
                HudLabel("Passo ${at + 1} di $total")
                // A long step scrolls inside its card, so the drawing and the buttons stay on screen.
                PccCard(Modifier.fillMaxWidth().weight(1f, fill = false)) {
                    Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (step.title.isNotEmpty()) Text(step.title, style = MaterialTheme.typography.titleLarge)
                        if (step.body.isNotEmpty()) Text(step.body, style = MaterialTheme.typography.bodyLarge)
                        step.why?.let { Text("A cosa serve: $it", style = MaterialTheme.typography.bodyLarge, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                    }
                }
                if (schema != null) PlainPage(schema, Modifier.fillMaxWidth().weight(1f))
                else Spacer(Modifier.weight(1f))
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                    OutlinedButton(enabled = at > 0, onClick = { onStep(-1) }) { Text("Indietro") }
                    if (speaks) OutlinedButton(onClick = onSay) { Text("Ripeti a voce") }
                    Button(onClick = { if (at < total - 1) onStep(1) else onClose() }) { Text(if (at < total - 1) "Fatto, avanti" else "Finito") }
                }
            }
        }
    }
}

@Composable
private fun CircuitDialog(page: CircuitPage, onClose: () -> Unit, bottom: @Composable () -> Unit) {
    val schema = remember(page) { page.schema() }
    var drawing by remember(page.id) { mutableStateOf(schema != null) }
    // A new number draws the page again, fitted to the screen.
    var fit by remember(page.id) { mutableIntStateOf(0) }
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Surface(Modifier.fillMaxSize()) {
            Column(Modifier.imePadding()) {
                Row(Modifier.fillMaxWidth().padding(start = 16.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(page.name, style = MaterialTheme.typography.titleLarge, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                    IconButton(onClick = onClose) { Icon(Icons.Rounded.Close, "Chiudi") }
                }
                if (schema != null) Row(Modifier.padding(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    FilterChip(selected = drawing, onClick = { drawing = true }, label = { Text("Schema") })
                    FilterChip(selected = !drawing, onClick = { drawing = false }, label = { Text("Montaggio e spesa") })
                    if (drawing) TextButton(onClick = { fit++ }) { Text("Tutto") }
                }
                val html = if (drawing) schema ?: page.html else page.html
                key(html, fit) { PlainPage(html, Modifier.fillMaxWidth().weight(1f)) }
                bottom()
            }
        }
    }
}

/** A page from the PC: no scripts, no files, no network. Pinch to zoom, drag to move. */
@Composable
private fun PlainPage(html: String, modifier: Modifier) {
    AndroidView(
        // Zoomed pages must not paint over the buttons above.
        modifier = modifier.clipToBounds(),
        factory = { context ->
            WebView(context).apply {
                // Without a size of its own the view follows the page, and a drawing sized on the screen gets height 0.
                layoutParams = ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
                settings.javaScriptEnabled = false
                settings.allowFileAccess = false
                settings.allowContentAccess = false
                settings.blockNetworkLoads = true
                settings.useWideViewPort = true
                settings.loadWithOverviewMode = true
                settings.setSupportZoom(true)
                settings.builtInZoomControls = true
                settings.displayZoomControls = false
                loadDataWithBaseURL(null, html, "text/html", "utf-8", null)
            }
        },
        onRelease = { it.destroy() },
    )
}
