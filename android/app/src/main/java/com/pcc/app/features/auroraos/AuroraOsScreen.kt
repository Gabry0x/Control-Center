package com.pcc.app.features.auroraos

import android.app.Activity
import android.content.Intent
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.commands.CommandPlan
import com.pcc.core.commands.CommandRun
import com.pcc.core.commands.CommandRunStatus
import com.pcc.core.model.ActionStatus
import com.pcc.core.model.RiskLevel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * The "Aurora OS" tab: the modules of Aurora's personal operating system. Comandi: write or say a command, see what
 * the PC will do, run it, see the real result. Ambienti: saved work environments activated with one tap. File: search
 * in the authorised folders. More modules (documents, memory, projects) join this tab as they are built.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun AuroraOsScreen() {
    val c = LocalContainer.current
    val cc = c.commands
    val state by cc.state.collectAsStateWithLifecycle()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    val online = connection == ConnectionState.CONNECTED
    val canDictate = remember { SpeechRecognizer.isRecognitionAvailable(context) }
    var module by rememberSaveable { mutableIntStateOf(0) }

    LaunchedEffect(online) { if (online) cc.loadHistory() }
    LaunchedEffect(state.text, online) { if (online) { delay(250); cc.refreshSuggestions() } }

    val dictate = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        val heard = r.data?.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)?.firstOrNull()
        if (r.resultCode == Activity.RESULT_OK && !heard.isNullOrBlank()) { cc.setText(heard); scope.launch { cc.plan(heard) } }
    }

    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.TopCenter) {
        Column(
            Modifier.widthIn(max = 720.dp).fillMaxWidth().verticalScroll(rememberScrollState()).padding(Tokens.pad),
            verticalArrangement = Arrangement.spacedBy(Tokens.gap),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("Aurora OS", style = MaterialTheme.typography.headlineMedium, modifier = Modifier.weight(1f))
                StatusPill(if (online) "PC online" else "PC non collegato", if (online) Tokens.ok else Tokens.muted)
            }
            ModuleSwitch(listOf("Comandi", "Ambienti", "File", "Documenti", "Memoria", "Progetti", "Frigo", "Circuiti", "Lezioni"), module) { module = it }
            if (module == 8) LessonsSection(online)
            else if (module == 7) CircuitsSection(online)
            else if (module == 6) FridgeSection(online)
            else if (module == 5) ProjectsSection(online, onNote = { id, title ->
                scope.launch { if (id != null) c.memory.open(id) else c.memory.openTitle(title) }
                module = 4
            })
            else if (module == 4) MemorySection(online)
            else if (module == 3) DocumentsSection(online)
            else if (module == 2) FilesSection(online, onAnalyze = { f -> c.documents.choose(f); module = 3 })
            else if (module == 1) AmbientiSection(online) else {
                HudLabel("Comandi")
                Row(verticalAlignment = Alignment.CenterVertically) {
                    OutlinedTextField(
                        value = state.text, onValueChange = cc::setText, modifier = Modifier.weight(1f),
                        placeholder = { Text("Es. «apri Discord e Spotify, volume al 25%»") },
                        singleLine = true, enabled = !state.busy,
                        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Go),
                        keyboardActions = KeyboardActions(onGo = { scope.launch { cc.plan() } }),
                        shape = RoundedCornerShape(Tokens.radiusM),
                    )
                    if (canDictate) IconButton(
                        onClick = {
                            dictate.launch(Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
                                .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
                                .putExtra(RecognizerIntent.EXTRA_LANGUAGE, "it-IT")
                                .putExtra(RecognizerIntent.EXTRA_PROMPT, "Di' un comando per il PC"))
                        },
                        enabled = !state.busy, modifier = Modifier.padding(start = 6.dp),
                    ) { Icon(Icons.Rounded.Mic, "Detta il comando", tint = MaterialTheme.colorScheme.primary) }
                }
                if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth())
                state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }

                state.plan?.takeIf { it.steps.isNotEmpty() }?.let { plan ->
                    PlanCard(plan, state.busy, onEdit = { cc.setText(plan.text) }, onRun = { scope.launch { cc.run() } })
                }
                state.run?.let { run -> RunCard(run) { cc.reset() } }

                if (state.plan == null && state.run == null && state.suggestions.isNotEmpty()) {
                    HudLabel("Suggerimenti")
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        state.suggestions.forEach { s ->
                            AssistChip(onClick = { cc.setText(s.command); scope.launch { cc.plan(s.command) } }, label = { Text("${s.category} · ${s.title}") })
                        }
                    }
                }
                if (state.history.isNotEmpty()) {
                    HudLabel("Recenti")
                    state.history.take(8).forEach { h ->
                        Row(
                            Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable(enabled = !state.busy) { cc.setText(h.text); scope.launch { cc.plan(h.text) } }
                                .background(MaterialTheme.colorScheme.surfaceContainer, RoundedCornerShape(Tokens.radiusS)).padding(horizontal = 12.dp, vertical = 10.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(h.text, modifier = Modifier.weight(1f), maxLines = 1)
                            val (label, color) = statusLabel(h.status)
                            Text(label, color = color, style = MaterialTheme.typography.labelMedium)
                        }
                    }
                }
                if (!online) Text("Collega il PC per usare i comandi: li capisce e li esegue lui.", color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            Spacer(Modifier.size(Tokens.pad))
        }
    }

    state.confirm?.let { message ->
        AlertDialog(
            onDismissRequest = { scope.launch { cc.confirm(false) } },
            title = { Text("Confermi?") },
            text = { Text(message) },
            confirmButton = { Button(onClick = { scope.launch { cc.confirm(true) } }) { Text("Esegui") } },
            dismissButton = { TextButton(onClick = { scope.launch { cc.confirm(false) } }) { Text("Annulla") } },
        )
    }
}

/** One pill per module, the chosen one lit; scrolls sideways when the modules do not fit (phone). */
@Composable
private fun ModuleSwitch(labels: List<String>, selected: Int, onSelect: (Int) -> Unit) {
    Row(
        Modifier.fillMaxWidth().background(MaterialTheme.colorScheme.surfaceContainer, RoundedCornerShape(Tokens.radiusM))
            .horizontalScroll(rememberScrollState()).padding(4.dp),
        horizontalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        labels.forEachIndexed { i, label ->
            val on = i == selected
            Box(
                Modifier.widthIn(min = 72.dp).heightIn(min = 44.dp)
                    .background(if (on) Tokens.violet.copy(alpha = 0.28f) else Color.Transparent, RoundedCornerShape(Tokens.radiusS))
                    .selectable(selected = on, role = Role.Tab, onClick = { onSelect(i) })
                    .padding(horizontal = 14.dp),
                contentAlignment = Alignment.Center,
            ) {
                Text(label, maxLines = 1, color = if (on) Tokens.violetLight else MaterialTheme.colorScheme.onSurfaceVariant,
                    style = MaterialTheme.typography.labelLarge, fontWeight = if (on) FontWeight.SemiBold else FontWeight.Normal)
            }
        }
    }
}

@Composable
private fun StatusPill(text: String, color: Color) {
    Row(Modifier.background(color.copy(alpha = 0.16f), CircleShape).padding(horizontal = 10.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(7.dp).background(color, CircleShape))
        Text(text, color = color, style = MaterialTheme.typography.labelMedium, modifier = Modifier.padding(start = 6.dp))
    }
}

@Composable
private fun PlanCard(plan: CommandPlan, busy: Boolean, onEdit: () -> Unit, onRun: () -> Unit) {
    PccCard(Modifier.fillMaxWidth()) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            HudLabel("Cosa farò · ${plan.steps.size} ${if (plan.steps.size == 1) "passo" else "passi"}", Modifier.weight(1f))
            if (plan.risk != RiskLevel.SAFE) Text(if (plan.risk == RiskLevel.CRITICAL) "Critico" else "Sensibile", color = Tokens.warn, style = MaterialTheme.typography.labelMedium)
        }
        Text(if (plan.byAi) "Interpretato da Aurora: controlla i passi prima di eseguire" else "Capito sul PC, senza AI",
            color = if (plan.byAi) Tokens.violetLight else Tokens.cyan, style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(bottom = 6.dp))
        plan.steps.forEachIndexed { i, s ->
            Row(Modifier.fillMaxWidth().padding(vertical = 3.dp).background(MaterialTheme.colorScheme.surfaceContainerHigh, RoundedCornerShape(Tokens.radiusS)).padding(10.dp)) {
                Text("${i + 1}", color = Tokens.violetLight, fontWeight = FontWeight.SemiBold, modifier = Modifier.widthIn(min = 20.dp))
                Column(Modifier.weight(1f)) {
                    Text(s.title, style = MaterialTheme.typography.bodyLarge)
                    s.problem?.let { Text(it, color = Tokens.danger, style = MaterialTheme.typography.bodySmall) }
                }
            }
        }
        if (plan.needsConfirmation) Text("Prima di partire il PC ti chiederà conferma.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Row(Modifier.fillMaxWidth().padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = onEdit, enabled = !busy, modifier = Modifier.weight(1f).heightIn(min = 48.dp)) { Text("Modifica") }
            Button(onClick = onRun, enabled = !busy && plan.canRun, modifier = Modifier.weight(2f).heightIn(min = 48.dp)) { Text("Esegui") }
        }
    }
}

@Composable
private fun RunCard(run: CommandRun, onNew: () -> Unit) {
    PccCard(Modifier.fillMaxWidth()) {
        val (_, color) = statusLabel(run.status)
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(run.message.ifBlank { statusLabel(run.status).first }, color = color, style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f))
            TextButton(onClick = onNew) { Text("Nuovo comando") }
        }
        run.steps.forEach { s ->
            Row(Modifier.padding(vertical = 3.dp), verticalAlignment = Alignment.Top) {
                val ok = s.status == ActionStatus.SUCCEEDED
                Icon(if (ok) Icons.Rounded.Check else Icons.Rounded.Close, null, tint = if (ok) Tokens.ok else Tokens.danger, modifier = Modifier.size(18.dp))
                Column(Modifier.padding(start = 8.dp)) {
                    Text(s.title, style = MaterialTheme.typography.bodyMedium)
                    if (s.message.isNotBlank()) Text(s.message + if (s.usedFallback) " (riserva)" else "", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
    }
}

private fun statusLabel(s: CommandRunStatus): Pair<String, Color> = when (s) {
    CommandRunStatus.SUCCEEDED -> "eseguito" to Tokens.ok
    CommandRunStatus.PARTIAL -> "in parte" to Tokens.warn
    CommandRunStatus.CONFIRMATION_REQUIRED -> "da confermare" to Tokens.warn
    CommandRunStatus.DENIED -> "non permesso" to Tokens.danger
    CommandRunStatus.INVALID -> "non valido" to Tokens.danger
    CommandRunStatus.FAILED -> "non riuscito" to Tokens.danger
}
