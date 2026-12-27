package com.pcc.app.features.auroraos

import android.app.Activity
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.key
import java.time.LocalDate
import com.pcc.core.commands.ProjectStatus
import com.pcc.core.commands.ProjectsController
import com.pcc.app.ui.components.LocalOsActions
import com.pcc.app.ui.components.OsActionBar
import com.pcc.app.ui.components.OsCommandBar
import com.pcc.app.ui.components.OsActionSlot
import com.pcc.app.ui.components.OsModule
import com.pcc.app.ui.components.OsModuleHeader
import com.pcc.app.ui.components.OsPill
import com.pcc.app.ui.components.OsSideMenu
import com.pcc.app.ui.components.OsStatus
import com.pcc.app.ui.components.OsTiles
import com.pcc.app.ui.components.OsToday
import com.pcc.app.ui.components.OsTodayCard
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
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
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
 * The "Aurora OS" tab: the modules of Aurora's personal operating system. It opens on a hub (the command bar, what
 * needs a look today, one tile per module); each module has its own page with its main actions fixed at the bottom,
 * and on wide screens a side menu stays on the left.
 */
@Composable
fun AuroraOsScreen() {
    val c = LocalContainer.current
    val cc = c.commands
    val state by cc.state.collectAsStateWithLifecycle()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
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

    // Every module's line on the hub: what it holds now, asked to the PC while the tab is open.
    val ambienti by c.ambienti.state.collectAsStateWithLifecycle()
    val files by c.files.state.collectAsStateWithLifecycle()
    val documents by c.documents.state.collectAsStateWithLifecycle()
    val memory by c.memory.state.collectAsStateWithLifecycle()
    val projects by c.projects.state.collectAsStateWithLifecycle()
    val plans by c.plans.state.collectAsStateWithLifecycle()
    val fridge by c.fridge.state.collectAsStateWithLifecycle()
    val circuits by c.circuits.state.collectAsStateWithLifecycle()
    LaunchedEffect(online, module == 0) {
        if (online && module == 0) {
            launch { c.ambienti.load() }
            launch { c.files.loadFolders() }
            launch { c.documents.loadModel() }
            launch { c.memory.load() }
            launch { c.projects.load() }
            launch { c.plans.load() }
            launch { c.fridge.load() }
            launch { c.circuits.load() }
        }
    }

    val today = remember { LocalDate.now() }
    val late = projects.agenda.filter { it.daysLeft <= 0 }
    val expiring = fridge.expired + fridge.soon
    val toReview = memory.status?.toReview ?: 0
    fun count(n: Int, one: String, many: String) = if (n == 1) "1 $one" else "$n $many"
    val status: (OsModule) -> OsStatus = { m ->
        when (m) {
            OsModule.AMBIENTI -> OsStatus(if (ambienti.loaded) count(ambienti.list.size, "ambiente salvato", "ambienti salvati") else "Il PC pronto con un tocco")
            OsModule.FILE -> OsStatus(files.folders?.let { count(it.folders.size, "cartella autorizzata", "cartelle autorizzate") } ?: "Cerca nei tuoi file")
            OsModule.DOCUMENTI -> OsStatus(if (documents.model?.ready == true) "Modello sul PC pronto" else "Riassunti, scadenze, domande")
            OsModule.MEMORIA -> if (toReview > 0) OsStatus(count(toReview, "cosa da rivedere", "cose da rivedere"), true)
                else OsStatus(memory.status?.let { count(it.count, "nota", "note") } ?: "Quello che Aurora ricorda")
            OsModule.PROGETTI -> if (late.isNotEmpty()) OsStatus(count(late.size, "attività da fare oggi", "attività da fare oggi"), true)
                else OsStatus(if (projects.loaded) count(projects.projects.count { ProjectStatus.of(it.status) == ProjectStatus.ACTIVE }, "progetto attivo", "progetti attivi") else "Progetti e attività")
            OsModule.FRIGO -> if (expiring.isNotEmpty()) OsStatus(count(expiring.size, "in scadenza", "in scadenza"), true)
                else OsStatus(if (fridge.loaded) count(fridge.items.size, "cosa in frigo", "cose in frigo") else "Scadenze del cibo")
            OsModule.CIRCUITI -> OsStatus(if (circuits.loaded && circuits.query.isEmpty()) count(circuits.items.size, "circuito", "circuiti") else "Schemi e montaggio")
            OsModule.LEZIONI -> OsStatus("Spiegate da Aurora")
            OsModule.PIANI -> when {
                plans.data.warnings.isNotEmpty() -> OsStatus(count(plans.data.warnings.size, "piano a rischio", "piani a rischio"), true)
                plans.data.proposal != null -> OsStatus("Aspetta il tuo «vai»", true)
                plans.data.session != null -> OsStatus("Sessione in corso", true)
                else -> OsStatus(plans.data.next?.let { "${it.`when`} · ${it.title}" } ?: "Studio e lavoro organizzati")
            }
        }
    }
    val todayItems = if (!online) emptyList() else buildList {
        if (expiring.isNotEmpty()) add(OsToday(expiring.joinToString(", ") { it.name }, if (fridge.expired.isNotEmpty()) "scaduto" else "in scadenza",
            if (fridge.expired.isNotEmpty()) Tokens.danger else Tokens.warn, OsModule.FRIGO))
        late.take(3).forEach { a ->
            add(OsToday("${a.project}: ${a.title}", if (a.daysLeft < 0) "in ritardo" else ProjectsController.whenText(a.due ?: "", today),
                if (a.daysLeft < 0) Tokens.danger else Tokens.warn, OsModule.PROGETTI))
        }
        plans.data.next?.takeIf { it.now }?.let { add(OsToday(it.title, "adesso", Tokens.violetLight, OsModule.PIANI)) }
        if (toReview > 0) add(OsToday(count(toReview, "cosa imparata da Aurora", "cose imparate da Aurora"), "da rivedere", Tokens.violetLight, OsModule.MEMORIA))
    }

    // Lezioni is a screen of its own: its tile opens it straight away, over the hub, with no page in between.
    val openLessons = LocalOpenLessons.current
    val open: (Int) -> Unit = { if (it == OsModule.LEZIONI.index && online) openLessons() else module = it }
    // Declared before the pages, so a page's own back (an open note, an editor) wins over it.
    BackHandler(enabled = module != 0) { module = 0 }

    BoxWithConstraints(Modifier.fillMaxSize()) {
        val wide = maxWidth >= 840.dp
        Row(Modifier.fillMaxSize()) {
            if (wide) OsSideMenu(module, online, status, open)
            Box(Modifier.weight(1f).fillMaxHeight(), contentAlignment = Alignment.TopCenter) {
                val current = OsModule.of(module)
                // A new page starts from its top, with its own action bar.
                key(module) {
                    val actions = remember { OsActionSlot() }
                    Column(Modifier.widthIn(max = 720.dp).fillMaxSize().padding(horizontal = Tokens.pad)) {
                        if (current != null) Box(Modifier.padding(top = Tokens.pad)) {
                            OsModuleHeader(current, status(current), online, if (wide) null else ({ open(0) }))
                        }
                        Column(
                            Modifier.weight(1f).fillMaxWidth().verticalScroll(rememberScrollState()).padding(vertical = Tokens.gap),
                            verticalArrangement = Arrangement.spacedBy(Tokens.gap),
                        ) {
                            CompositionLocalProvider(LocalOsActions provides actions) {
                                when (current) {
                                    OsModule.AMBIENTI -> AmbientiSection(online)
                                    OsModule.FILE -> FilesSection(online, onAnalyze = { f -> c.documents.choose(f); module = OsModule.DOCUMENTI.index })
                                    OsModule.DOCUMENTI -> DocumentsSection(online)
                                    OsModule.MEMORIA -> MemorySection(online)
                                    OsModule.PROGETTI -> ProjectsSection(online, onNote = { id, title ->
                                        scope.launch { if (id != null) c.memory.open(id) else c.memory.openTitle(title) }
                                        module = OsModule.MEMORIA.index
                                    })
                                    OsModule.FRIGO -> FridgeSection(online)
                                    OsModule.CIRCUITI -> CircuitsSection(online)
                                    OsModule.LEZIONI -> LessonsSection(online)
                                    OsModule.PIANI -> PlansSection(online)
                                    null -> {
                                        if (!wide) Row(verticalAlignment = Alignment.CenterVertically) {
                                            Text("Aurora OS", style = MaterialTheme.typography.headlineMedium, modifier = Modifier.weight(1f))
                                            OsPill(online)
                                        }
                                        OsCommandBar(
                                            text = state.text, busy = state.busy, onText = cc::setText, onGo = { scope.launch { cc.plan() } },
                                            onDictate = if (!canDictate) null else ({
                                                dictate.launch(Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
                                                    .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
                                                    .putExtra(RecognizerIntent.EXTRA_LANGUAGE, "it-IT")
                                                    .putExtra(RecognizerIntent.EXTRA_PROMPT, "Di' un comando per il PC"))
                                            }),
                                        )
                                        // What was done lately and what the PC suggests, one tap away.
                                        val quick = (state.history.take(3).map { it.text } + state.suggestions.map { it.command }).distinct().take(8)
                                        if (state.plan == null && state.run == null && quick.isNotEmpty()) Row(
                                            Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp),
                                        ) {
                                            quick.forEach { q ->
                                                AssistChip(enabled = !state.busy, onClick = { cc.setText(q); scope.launch { cc.plan(q) } },
                                                    label = { Text(q, maxLines = 1) }, shape = CircleShape, modifier = Modifier.heightIn(min = 40.dp))
                                            }
                                        }
                                        if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth())
                                        state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }

                                        state.plan?.takeIf { it.steps.isNotEmpty() }?.let { plan ->
                                            PlanCard(plan, state.busy, onEdit = { cc.setText(plan.text) }, onRun = { scope.launch { cc.run() } })
                                        }
                                        state.run?.let { run -> RunCard(run) { cc.reset() } }

                                        if (!online) Text("Collega il PC per usare i comandi: li capisce e li esegue lui.", color = MaterialTheme.colorScheme.onSurfaceVariant)
                                        OsTodayCard(todayItems) { open(it.index) }
                                        OsTiles(if (wide) 4 else 2, status) { open(it.index) }
                                    }
                                }
                            }
                        }
                        OsActionBar(actions, Modifier.padding(bottom = 12.dp))
                    }
                }
            }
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
