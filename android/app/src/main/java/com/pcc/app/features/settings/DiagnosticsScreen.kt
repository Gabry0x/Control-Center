package com.pcc.app.features.settings

import android.content.Intent
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.KeyValue
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens

@Composable
fun DiagnosticsScreen(onBack: () -> Unit) {
    val c = LocalContainer.current
    val context = LocalContext.current
    val local by c.diagnostics.lines.collectAsStateWithLifecycle()
    val state by c.events.state.collectAsStateWithLifecycle()
    var tab by remember { mutableStateOf(0) }
    var agentLines by remember { mutableStateOf<List<String>>(emptyList()) }
    var info by remember { mutableStateOf<String?>(null) }
    LaunchedEffect(tab) {
        if (tab == 1) agentLines = runCatching { c.agent()!!.audit(300).map { "${it.timestamp.take(19)} [${it.source}] ${it.actionType} → ${it.status}: ${it.message}" } }
            .getOrElse { listOf("Cannot read agent audit log: ${it.message}") }
        info = runCatching { c.agent()?.info()?.let { "${it.name} · agent ${it.version} · API ${it.apiVersion} · ${it.platform}" } }.getOrNull()
    }
    val lines = if (tab == 0) local else agentLines
    Column(Modifier.fillMaxSize().padding(Tokens.pad)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Back") }
            Text("Diagnostics", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
            TextButton(onClick = {
                val text = if (tab == 0) c.diagnostics.exportText() else agentLines.joinToString("\n")
                context.startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text), "Export logs"))
            }) { Text("Export") }
        }
        PccCard {
            KeyValue("Connection", state.name.lowercase())
            KeyValue("Last error", c.events.lastError ?: "—")
            KeyValue("Agent", info ?: "—")
            KeyValue("Action types", "${c.engine.descriptors().size} (${c.engine.remoteDescriptors.value.size} from PC)")
        }
        Row(Modifier.padding(vertical = 8.dp)) {
            FilterChip(tab == 0, { tab = 0 }, { Text("This phone") }, Modifier.padding(end = 6.dp))
            FilterChip(tab == 1, { tab = 1 }, { Text("PC audit log") })
        }
        LazyColumn { items(lines) { Text(it, fontFamily = FontFamily.Monospace, style = MaterialTheme.typography.labelSmall, modifier = Modifier.padding(vertical = 2.dp)) } }
    }
}
