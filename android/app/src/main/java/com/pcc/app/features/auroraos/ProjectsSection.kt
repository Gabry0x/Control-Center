package com.pcc.app.features.auroraos

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Description
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.FilterChip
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
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.ui.components.OsActions
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.commands.ProjectInfo
import com.pcc.core.commands.ProjectStatus
import com.pcc.core.commands.ProjectTaskInfo
import com.pcc.core.commands.ProjectsController
import com.pcc.core.commands.TaskPriority
import kotlinx.coroutines.launch
import java.time.LocalDate

/**
 * Progetti in the Aurora OS tab: projects and tasks saved in Aurora's memory folder on the PC. Here the user changes
 * them directly; when asked by voice («aggiungi alla tesi…»), Aurora shows what changes and waits for the yes.
 */
@Composable
fun ProjectsSection(online: Boolean, onNote: (id: String?, title: String) -> Unit = { _, _ -> }) {
    val pc = LocalContainer.current.projects
    val state by pc.state.collectAsStateWithLifecycle()

    LaunchedEffect(online) { if (online) pc.load() }
    BackHandler(enabled = state.openId != null) { pc.open(null) }

    if (!online) {
        Text("Collega il PC: i progetti e i piani stanno nella cartella della memoria sul PC.", color = MaterialTheme.colorScheme.onSurfaceVariant)
        return
    }
    if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth())
    state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
    state.notice?.let { n ->
        Row(Modifier.fillMaxWidth().background(Tokens.ok.copy(alpha = 0.12f), RoundedCornerShape(Tokens.radiusS)).padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically) {
            Text(n, modifier = Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium)
            IconButton(onClick = pc::dismissNotice) { Icon(Icons.Rounded.Close, "Chiudi") }
        }
    }
    val open = state.open
    // One project: its page. Otherwise what to do now beside the list (two columns on a tablet).
    if (open != null) {
        PlansNow(online, inside = true)
        ProjectView(open, onNote)
    } else PlansColumns(
        main = { Column(verticalArrangement = Arrangement.spacedBy(Tokens.gap)) { PlansNow(online) } },
        list = { Column(verticalArrangement = Arrangement.spacedBy(Tokens.gap)) { ProjectList() } },
    )
    state.project?.let { ProjectDialog() }
    state.task?.let { if (open != null) TaskDialog() }
}

private fun color(hex: String): Color = runCatching { Color(android.graphics.Color.parseColor(hex)) }.getOrDefault(Tokens.violet)

@Composable
private fun ProjectList() {
    val pc = LocalContainer.current.projects
    val state by pc.state.collectAsStateWithLifecycle()
    val today = remember { LocalDate.now() }
    val plans by LocalContainer.current.plans.state.collectAsStateWithLifecycle()
    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        ProjectStatus.entries.forEach { s -> FilterChip(selected = state.filter == s, onClick = { pc.setFilter(s) }, label = { Text(s.label) }) }
    }
    if (state.agenda.isNotEmpty() && state.filter == ProjectStatus.ACTIVE) PccCard(Modifier.fillMaxWidth()) {
        HudLabel("Oggi e in ritardo")
        state.agenda.take(6).forEach { a ->
            Row(Modifier.fillMaxWidth().clickable { pc.open(a.projectId) }.padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(ProjectsController.whenText(a.due ?: "", today), color = if (a.daysLeft < 0) Tokens.danger else if (a.daysLeft == 0) Tokens.warn else Tokens.muted,
                    style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(0.25f))
                Text(a.title, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(0.5f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(a.project, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(0.25f),
                    maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
    }
    if (state.loaded && state.shown.isEmpty()) Text(
        if (state.filter == ProjectStatus.ACTIVE) "Nessun progetto attivo. Creane uno, o dillo ad Aurora: «crea il progetto tesi»." else "Nessun progetto qui.",
        color = MaterialTheme.colorScheme.onSurfaceVariant)
    state.shown.forEach { p ->
        PccCard(Modifier.fillMaxWidth().clickable { pc.open(p.id) }) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(10.dp).background(color(p.color), CircleShape))
                Text(p.name, style = MaterialTheme.typography.titleMedium, modifier = Modifier.weight(1f).padding(start = 8.dp), maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(when (ProjectStatus.of(p.status)) { ProjectStatus.ACTIVE -> "Attivo"; ProjectStatus.PAUSED -> "In pausa"; ProjectStatus.FINISHED -> "Concluso" },
                    style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            LinearProgressIndicator(progress = { ProjectsController.fraction(p) }, color = color(p.color), modifier = Modifier.fillMaxWidth().padding(vertical = 6.dp))
            Row {
                Text(ProjectsController.progress(p), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(1f))
                Text(ProjectsController.nextLine(p, today), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            plans.data.plans.firstOrNull { it.projectId == p.id }?.rows?.firstOrNull { !it.done }?.let {
                Text("${it.day} · ${it.time}", style = MaterialTheme.typography.bodySmall, color = Tokens.cyan)
            }
        }
    }
    // Plans without a project (there is room for 200 projects) are not lost.
    if (state.filter == ProjectStatus.ACTIVE) plans.data.plans.filter { plan -> state.projects.none { it.id == plan.projectId } }.forEach { PlanSummaryCard(it) }
    Row(verticalAlignment = Alignment.CenterVertically) {
        Text("Salvati nella cartella della memoria (anche su Drive, se è lì). Aurora li vede quando ne parli.",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(1f))
    }
    OsActions {
        Button(onClick = pc::newProject, modifier = Modifier.weight(1f).heightIn(min = 52.dp)) {
            Icon(Icons.Rounded.Add, null, modifier = Modifier.size(18.dp))
            Text("Nuovo progetto", modifier = Modifier.padding(start = 6.dp))
        }
    }
}

@Composable
private fun ProjectView(p: ProjectInfo, onNote: (id: String?, title: String) -> Unit) {
    val pc = LocalContainer.current.projects
    val memory = LocalContainer.current.memory
    var related by remember(p.id) { mutableStateOf<List<com.pcc.core.commands.MemoryNote>?>(null) }
    LaunchedEffect(p.id, p.notes) { related = memory.related(p.name, p.notes) }
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    val today = remember { LocalDate.now() }
    var deleting by remember { mutableStateOf(false) }
    val g = pc.groups(p)
    val plans = LocalContainer.current.plans
    val planState by plans.state.collectAsStateWithLifecycle()
    val mine = planState.data.plans.filter { it.projectId == p.id }
    val rows = mine.flatMap { it.rows }
    TextButton(onClick = { pc.open(null) }) {
        Icon(Icons.AutoMirrored.Rounded.ArrowBack, null, modifier = Modifier.size(18.dp))
        Text("Progetti", modifier = Modifier.padding(start = 6.dp))
    }
    PccCard(Modifier.fillMaxWidth()) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(10.dp).background(color(p.color), CircleShape))
            Text(p.name, style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f).padding(start = 8.dp))
            TextButton(onClick = { pc.editProject(p) }) { Text("Modifica") }
        }
        Text(listOfNotNull(p.deadline?.let { "Consegna " + com.pcc.core.commands.DocumentsController.italianDate(it) }, ProjectsController.progress(p)).joinToString(" · "),
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        p.description?.let { Text(it, style = MaterialTheme.typography.bodyMedium) }
    }
    if (p.status == ProjectStatus.ACTIVE.wire && planState.data.session?.let { s -> rows.none { it.blockId == s.blockId } } != false) WorkButton(
        rows.firstOrNull { !it.done }?.title ?: g.late.firstOrNull()?.title ?: g.todo.firstOrNull()?.title ?: p.name,
        planState.busy, onClick = { scope.launch { plans.startProject(p.id) } })
    mine.forEach { plan ->
        plan.resume?.let { Text("Eri rimasto qui: $it", style = MaterialTheme.typography.bodySmall, color = Tokens.cyan) }
    }
    val materials = mine.flatMap { it.materials }
    if (materials.isNotEmpty()) PccCard(Modifier.fillMaxWidth()) { PlanMaterials(materials) }
    OsActions {
        Button(onClick = pc::newTask, modifier = Modifier.weight(1f).heightIn(min = 52.dp)) {
            Icon(Icons.Rounded.Add, null, modifier = Modifier.size(18.dp))
            Text("Aggiungi un'attività", modifier = Modifier.padding(start = 6.dp))
        }
    }
    val times = rows.filter { !it.done && it.taskId != null }.groupBy { it.taskId!! }.mapValues { (_, r) -> r.joinToString(" e ") { "${it.day} · ${it.time}" } }
    TaskGroup("In ritardo", Tokens.danger, g.late, today, times)
    TaskGroup("Da fare", MaterialTheme.colorScheme.onSurfaceVariant, g.todo, today, times)
    TaskGroup("Fatte di recente", Tokens.ok, g.recentlyDone, today)
    // Memoria: the notes the project links ([[…]]) and those that talk about it (by words, and by meaning with EmbeddingGemma on the PC).
    val shown = related.orEmpty()
    val missing = p.notes.filter { t -> shown.none { it.title.equals(t, ignoreCase = true) } }
    if (shown.isNotEmpty() || missing.isNotEmpty()) {
        HudLabel("Note in Memoria")
        shown.forEach { n ->
            Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable { onNote(n.id, n.title) }.padding(horizontal = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Rounded.Description, null, tint = Tokens.violet, modifier = Modifier.size(18.dp))
                Column(Modifier.weight(1f).padding(start = 10.dp)) {
                    Text(n.title, style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    if (n.excerpt.isNotBlank()) Text(n.excerpt, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
        }
        missing.forEach { t ->
            TextButton(onClick = { onNote(null, t) }) { Text("Scrivi la nota «$t»") }
        }
    }
    if (p.tasks.isEmpty()) Text("Nessuna attività. Puoi anche farle trovare in un documento: Documenti → Attività.",
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    Text("A voce: «aggiungi a ${p.name} …», «segna come fatta …», «cosa devo fare questa settimana?». Aurora ti chiede sempre prima di cambiare.",
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    TextButton(onClick = { deleting = true }) { Text("Cancella il progetto", color = Tokens.danger) }
    if (deleting) AlertDialog(
        onDismissRequest = { deleting = false },
        title = { Text("Cancellare «${p.name}»?") },
        text = { Text("Il progetto e le sue ${p.tasks.size} attività vengono tolti dalla cartella della memoria (resta il backup di oggi).") },
        confirmButton = { Button(onClick = { deleting = false; scope.launch { pc.deleteProject(p.id) } }) { Text("Cancella") } },
        dismissButton = { TextButton(onClick = { deleting = false }) { Text("Annulla") } },
    )
}

@Composable
private fun TaskGroup(title: String, tint: Color, tasks: List<ProjectTaskInfo>, today: LocalDate, times: Map<String, String> = emptyMap()) {
    if (tasks.isEmpty()) return
    val pc = LocalContainer.current.projects
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    Text(title.uppercase(), color = tint, style = MaterialTheme.typography.labelMedium, modifier = Modifier.padding(top = 4.dp))
    tasks.forEach { t ->
        Row(
            Modifier.fillMaxWidth().background(MaterialTheme.colorScheme.surfaceContainer, RoundedCornerShape(Tokens.radiusS))
                .clickable { pc.editTask(t) }.heightIn(min = 52.dp).padding(end = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Checkbox(checked = t.done, onCheckedChange = { scope.launch { pc.toggleDone(t) } })
            Column(Modifier.weight(1f)) {
                Text(t.title, style = MaterialTheme.typography.bodyLarge, textDecoration = if (t.done) TextDecoration.LineThrough else null,
                    maxLines = 2, overflow = TextOverflow.Ellipsis)
                Text(ProjectsController.taskMeta(t, today), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 1, overflow = TextOverflow.Ellipsis)
                times[t.id]?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = Tokens.cyan) }
            }
            if (!t.done) {
                val pr = TaskPriority.of(t.priority)
                val c = when (pr) { TaskPriority.HIGH -> Tokens.danger; TaskPriority.MEDIUM -> Tokens.violetLight; TaskPriority.LOW -> Tokens.muted }
                Text(pr.label, color = c, style = MaterialTheme.typography.labelSmall,
                    modifier = Modifier.background(c.copy(alpha = 0.14f), RoundedCornerShape(999.dp)).padding(horizontal = 8.dp, vertical = 2.dp))
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun TaskDialog() {
    val pc = LocalContainer.current.projects
    val state by pc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    val d = state.task ?: return
    AlertDialog(
        onDismissRequest = pc::closeTask,
        title = { Text(if (d.id == null) "Nuova attività" else "Attività") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(d.title, { v -> pc.updateTask { it.copy(title = v.take(200)) } }, label = { Text("Cosa c'è da fare") }, modifier = Modifier.fillMaxWidth())
                OutlinedTextField(d.due, { v -> pc.updateTask { it.copy(due = v.filter { c -> c.isDigit() || c == '-' }.take(10)) } },
                    label = { Text("Entro (AAAA-MM-GG, facoltativo)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                HudLabel("Priorità")
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    TaskPriority.entries.forEach { p -> FilterChip(selected = d.priority == p, onClick = { pc.updateTask { it.copy(priority = p) } }, label = { Text(p.label) }) }
                }
                OutlinedTextField(d.note, { v -> pc.updateTask { it.copy(note = v.take(1000)) } }, label = { Text("Nota (facoltativa)") }, modifier = Modifier.fillMaxWidth())
                state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodySmall) }
                if (d.id != null) TextButton(onClick = {
                    val t = state.open?.tasks?.firstOrNull { it.id == d.id } ?: return@TextButton
                    scope.launch { pc.deleteTask(t) }
                }) { Text("Cancella l'attività", color = Tokens.danger) }
            }
        },
        confirmButton = { Button(onClick = { scope.launch { pc.saveTask() } }, enabled = d.title.isNotBlank() && !state.busy) { Text("Salva") } },
        dismissButton = { TextButton(onClick = pc::closeTask) { Text("Annulla") } },
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ProjectDialog() {
    val pc = LocalContainer.current.projects
    val state by pc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    val d = state.project ?: return
    AlertDialog(
        onDismissRequest = pc::closeProject,
        title = { Text(if (d.id == null) "Nuovo progetto" else "Modifica progetto") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(d.name, { v -> pc.updateProject { it.copy(name = v.take(80)) } }, label = { Text("Nome") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                OutlinedTextField(d.description, { v -> pc.updateProject { it.copy(description = v.take(1000)) } }, label = { Text("Descrizione (facoltativa)") },
                    modifier = Modifier.fillMaxWidth())
                OutlinedTextField(d.deadline, { v -> pc.updateProject { it.copy(deadline = v.filter { c -> c.isDigit() || c == '-' }.take(10)) } },
                    label = { Text("Consegna (AAAA-MM-GG, facoltativa)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                if (d.id != null) FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    ProjectStatus.entries.forEach { s ->
                        FilterChip(selected = d.status == s, onClick = { pc.updateProject { it.copy(status = s) } },
                            label = { Text(when (s) { ProjectStatus.ACTIVE -> "Attivo"; ProjectStatus.PAUSED -> "In pausa"; ProjectStatus.FINISHED -> "Concluso" }) })
                    }
                }
                state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodySmall) }
            }
        },
        confirmButton = { Button(onClick = { scope.launch { pc.saveProject() } }, enabled = d.name.isNotBlank() && !state.busy) { Text(if (d.id == null) "Crea" else "Salva") } },
        dismissButton = { TextButton(onClick = pc::closeProject) { Text("Annulla") } },
    )
}
