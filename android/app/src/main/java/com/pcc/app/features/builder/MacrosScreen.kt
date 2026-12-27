package com.pcc.app.features.builder

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.features.workspace.ResultDialog
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.model.ActionResult
import com.pcc.core.model.Actions
import com.pcc.core.model.Macro
import kotlinx.coroutines.launch

/** Macro editor: ordered steps, delays (action.delay) and error handling, built only from registered actions. */
@Composable
fun MacrosScreen(onBack: () -> Unit) {
    val c = LocalContainer.current
    val ws by c.workspace.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    var editing by remember { mutableStateOf<Macro?>(null) }
    var result by remember { mutableStateOf<Pair<String, ActionResult>?>(null) }
    var deleting by remember { mutableStateOf<Macro?>(null) }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(Tokens.pad)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Back") }
            Text("Macros", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
            TextButton(onClick = { editing = Macro("", "", emptyList()) }) { Text("+ New") }
        }
        com.pcc.app.features.home.MainPcBanner()
        val pcOff by c.pcOff.collectAsStateWithLifecycle()
        ws.macros.forEach { m ->
            PccCard(Modifier.fillMaxWidth().padding(vertical = 6.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text(m.name, style = MaterialTheme.typography.titleMedium)
                        Text(m.steps.joinToString(" → ") { it.name ?: it.type }, style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                    }
                    IconButton(enabled = pcOff?.contains("macro.run") != true,
                        onClick = { scope.launch { result = m.name to c.engine.execute(Actions.of("macro.run", m.name, "macro" to m.id)) } }) { Icon(Icons.Filled.PlayArrow, "Run") }
                }
                Row {
                    TextButton(onClick = { editing = m }) { Text("Edit") }
                    TextButton(onClick = {
                        // Pin the macro on the first section as a button.
                        ws.sections.firstOrNull()?.let { s -> c.workspace.addButton(s.id, com.pcc.core.model.DashboardButton("", m.name, Actions.of("macro.run", m.name, "macro" to m.id), "playlist_play", s.color)) }
                    }) { Text("Add as button") }
                    TextButton(onClick = { deleting = m }) { Text("Delete", color = Tokens.danger) }
                }
            }
        }
        if (ws.macros.isEmpty()) Text("No macros yet. A macro is a sequence of actions, e.g. University Mode: open Chrome, MATLAB, LTspice, set volume to 35%.", color = Tokens.muted)
    }

    editing?.let { m ->
        var name by remember(m) { mutableStateOf(m.name) }
        var steps by remember(m) { mutableStateOf(m.steps) }
        var errors by remember(m) { mutableStateOf<List<String>>(emptyList()) }
        AlertDialog(onDismissRequest = { editing = null }, title = { Text(if (m.id.isBlank()) "New macro" else "Edit macro") },
            text = {
                Column(Modifier.verticalScroll(rememberScrollState())) {
                    OutlinedTextField(name, { name = it.take(40) }, label = { Text("Name") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    StepsEditor(steps) { steps = it }
                    Text("Tip: add a \"Wait\" step for delays. A failing step stops the macro.", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                    errors.forEach { Text("• $it", color = Tokens.danger) }
                }
            },
            confirmButton = {
                TextButton(enabled = name.isNotBlank() && steps.isNotEmpty(), onClick = {
                    errors = steps.flatMap { c.localHandlers.validateStoredAction(it) }
                    if (errors.isEmpty()) { c.workspace.upsertMacro(m.copy(name = name.trim(), steps = steps)); editing = null }
                }) { Text("Save") }
            },
            dismissButton = { TextButton(onClick = { editing = null }) { Text("Cancel") } })
    }
    deleting?.let { m ->
        AlertDialog(onDismissRequest = { deleting = null }, title = { Text("Delete macro \"${m.name}\"?") },
            confirmButton = { TextButton(onClick = { c.workspace.deleteMacro(m.id); deleting = null }) { Text("Delete", color = Tokens.danger) } },
            dismissButton = { TextButton(onClick = { deleting = null }) { Text("Cancel") } })
    }
    result?.let { (t, r) -> ResultDialog(t, r) { result = null } }
}
