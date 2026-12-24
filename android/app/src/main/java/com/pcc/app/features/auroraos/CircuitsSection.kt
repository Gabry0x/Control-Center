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
import androidx.compose.runtime.rememberCoroutineScope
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
import com.pcc.core.commands.CircuitPage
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
    val scope = rememberCoroutineScope()

    LaunchedEffect(online) { if (online) cc.load() }

    if (!online) {
        Text(CircuitsController.NO_PC + ".", color = MaterialTheme.colorScheme.onSurfaceVariant)
        return
    }
    HudLabel("Circuiti")
    if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth())
    state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
    if (state.loaded && state.items.isEmpty())
        Text("Nessun circuito ancora. Chiedi ad Aurora «progettami un semaforo con Arduino».", color = MaterialTheme.colorScheme.onSurfaceVariant)
    state.items.forEach { item ->
        PccCard(Modifier.fillMaxWidth().clickable(enabled = !state.busy) { scope.launch { cc.open(item.id) } }) {
            Text(item.name, style = MaterialTheme.typography.titleMedium)
            val color = if (item.total > 0 && item.passed == item.total) Tokens.ok else Tokens.warn
            Text("${item.created.take(10)} · ${item.outcome}", color = color, style = MaterialTheme.typography.bodySmall)
        }
    }
    state.open?.takeIf { !state.preview }?.let { CircuitDialog(it, cc::close) }
}

/** The circuit Aurora has just made, over whatever screen is open: approve it, or say what to change. */
@Composable
fun CircuitPreview() {
    val container = LocalContainer.current
    val state by container.circuits.state.collectAsStateWithLifecycle()
    val asking by container.jarvis.asking.collectAsStateWithLifecycle()
    val page = state.open?.takeIf { state.preview } ?: return
    CircuitDialog(page, container.circuits::close) {
        var change by remember(page.id) { mutableStateOf("") }
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedTextField(change, { change = it }, Modifier.fillMaxWidth(), label = { Text("Cosa vuoi cambiare?") }, maxLines = 3)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(onClick = container.circuits::close) { Text("Va bene") }
                // While Aurora is still finishing her answer a new request would be lost.
                OutlinedButton(enabled = change.isNotBlank() && !asking, onClick = {
                    container.jarvis.submit("Modifica il circuito appena fatto: ${change.trim()}")
                    container.circuits.close()
                }) { Text("Cambia") }
            }
        }
    }
}

@Composable
private fun CircuitDialog(page: CircuitPage, onClose: () -> Unit, bottom: @Composable () -> Unit = {}) {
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
