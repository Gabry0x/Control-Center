package com.pcc.app.features.auroraos

import android.webkit.WebView
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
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
    state.open?.let { CircuitDialog(it, cc::close) }
}

@Composable
private fun CircuitDialog(page: CircuitPage, onClose: () -> Unit) {
    Dialog(onDismissRequest = onClose, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Surface(Modifier.fillMaxSize()) {
            Column {
                Row(Modifier.fillMaxWidth().padding(start = 16.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(page.name, style = MaterialTheme.typography.titleLarge, maxLines = 1, modifier = Modifier.weight(1f))
                    IconButton(onClick = onClose) { Icon(Icons.Rounded.Close, "Chiudi") }
                }
                // Plain page from the PC: no scripts, no files, no network. Pinch to zoom the drawing.
                AndroidView(
                    modifier = Modifier.fillMaxSize(),
                    factory = { context ->
                        WebView(context).apply {
                            settings.javaScriptEnabled = false
                            settings.allowFileAccess = false
                            settings.allowContentAccess = false
                            settings.blockNetworkLoads = true
                            settings.builtInZoomControls = true
                            settings.displayZoomControls = false
                            loadDataWithBaseURL(null, page.html, "text/html", "utf-8", null)
                        }
                    },
                    onRelease = { it.destroy() },
                )
            }
        }
    }
}
