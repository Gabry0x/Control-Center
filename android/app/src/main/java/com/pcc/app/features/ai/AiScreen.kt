package com.pcc.app.features.ai

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Send
import androidx.compose.material.icons.filled.DeleteSweep
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.ai.AssistantEvent
import com.pcc.core.ai.Role
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

private val EXAMPLES = listOf("Apri Discord e Spotify", "Il PC sta scaldando troppo?", "Abbassa il volume al 30%", "Mostrami i processi che usano più RAM",
    "Crea una dashboard Università con MATLAB, LTspice, KiCad e Chrome")

@Composable
fun AiScreen() {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    val messages by c.assistant.messages.collectAsStateWithLifecycle()
    val settings by c.settings.state.collectAsStateWithLifecycle()
    var input by remember { mutableStateOf("") }
    var job by remember { mutableStateOf<Job?>(null) }
    val activity = remember { mutableStateListOf<String>() }
    val list = rememberLazyListState()

    LaunchedEffect(Unit) {
        c.assistant.events.collect { e ->
            when (e) {
                is AssistantEvent.Thinking -> activity.add("Thinking… (step ${e.round})")
                is AssistantEvent.ToolStarted -> activity.add("▶ ${e.tool}")
                is AssistantEvent.ToolFinished -> activity.add("${if (e.result.isSuccess) "✓" else "✗"} ${e.tool}: ${e.result.message.take(80)}")
                is AssistantEvent.Reply, is AssistantEvent.Failed -> activity.clear()
            }
        }
    }
    LaunchedEffect(messages.size) { if (messages.isNotEmpty()) list.animateScrollToItem(messages.size - 1) }

    fun send(text: String) {
        if (text.isBlank() || job?.isActive == true) return
        input = ""
        job = scope.launch { c.assistant.send(text.trim()) }
    }

    Column(Modifier.fillMaxSize().imePadding()) {
        Row(Modifier.fillMaxWidth().padding(start = Tokens.pad, top = 16.dp), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Assistant", style = MaterialTheme.typography.headlineMedium)
                Text("${settings.ai.provider.label} · ${settings.ai.model} · mode: ${settings.aiPolicy.mode.name.lowercase()}", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
            }
            IconButton(onClick = { scope.launch { c.assistant.clear() } }) { Icon(Icons.Filled.DeleteSweep, "Clear history") }
        }
        LazyColumn(Modifier.weight(1f).fillMaxWidth().padding(horizontal = Tokens.pad), state = list, verticalArrangement = Arrangement.spacedBy(8.dp)) {
            if (messages.isEmpty()) items(EXAMPLES) { ex -> AssistChip(onClick = { send(ex) }, label = { Text(ex) }) }
            items(messages) { m ->
                when (m.role) {
                    Role.USER -> Bubble(m.text, mine = true)
                    Role.ASSISTANT -> {
                        if (m.text.isNotBlank()) Bubble(m.text, mine = false)
                        m.toolCalls.forEach { t -> Text("🔧 ${t.name} ${t.arguments.toString().take(120)}", style = MaterialTheme.typography.labelSmall, color = Tokens.muted) }
                    }
                    Role.TOOL -> Text((if (m.isError) "✗ " else "✓ ") + (m.toolName ?: "tool") + ": " + m.text.take(160), style = MaterialTheme.typography.labelSmall, color = if (m.isError) Tokens.danger else Tokens.muted)
                }
            }
        }
        if (job?.isActive == true) {
            LinearProgressIndicator(Modifier.fillMaxWidth())
            activity.takeLast(3).forEach { Text(it, style = MaterialTheme.typography.labelSmall, color = Tokens.muted, modifier = Modifier.padding(horizontal = Tokens.pad)) }
        }
        Row(Modifier.padding(Tokens.pad), verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(input, { input = it }, placeholder = { Text("Ask or give a command…") }, modifier = Modifier.weight(1f), maxLines = 4)
            if (job?.isActive == true) IconButton(onClick = { job?.cancel() }) { Icon(Icons.Filled.Stop, "Stop", tint = Tokens.danger) }
            else IconButton(onClick = { send(input) }) { Icon(Icons.AutoMirrored.Filled.Send, "Send") }
        }
    }
}

@Composable
private fun Bubble(text: String, mine: Boolean) {
    Box(Modifier.fillMaxWidth(), contentAlignment = if (mine) Alignment.CenterEnd else Alignment.CenterStart) {
        Text(text, Modifier.widthIn(max = 320.dp)
            .background(if (mine) MaterialTheme.colorScheme.primary.copy(alpha = 0.25f) else MaterialTheme.colorScheme.surfaceContainerHigh, RoundedCornerShape(14.dp))
            .padding(12.dp))
    }
}
