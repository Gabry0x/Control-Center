package com.pcc.app.features.auroraos

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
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
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.ui.components.OsActions
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.commands.Ambiente
import com.pcc.core.commands.AmbienteApp
import com.pcc.core.commands.AmbientiController
import com.pcc.core.commands.DisplayInfo
import com.pcc.core.commands.SpotPreset
import com.pcc.core.commands.describeSpot
import com.pcc.core.model.ActionResult
import com.pcc.core.model.Macro
import kotlinx.coroutines.launch

/**
 * Ambienti in the Aurora OS tab: the PC's saved work environments, each activated with one tap (the same thing
 * Aurora does for «attiva l'ambiente Lavoro»). Everything shown comes from the PC; nothing is invented here.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun AmbientiSection(online: Boolean) {
    val c = LocalContainer.current
    val ac = c.ambienti
    val state by ac.state.collectAsStateWithLifecycle()
    val workspace by c.workspace.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    var askName by remember { mutableStateOf(false) }

    LaunchedEffect(online) { if (online) ac.load() }
    BackHandler(enabled = state.editing != null) { ac.closeEditor() }

    if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth())
    state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }

    val editing = state.editing
    when {
        editing != null -> AmbienteEditor(
            a = editing, displays = state.displays, macros = workspace.macros, busy = state.busy,
            onChange = ac::update, onCancel = ac::closeEditor,
            onSave = { scope.launch { ac.save() } },
            onDelete = { scope.launch { ac.delete(editing.id) } },
        )
        state.result != null -> ActivationResult(
            label = state.resultFor.orEmpty(), result = state.result!!, busy = state.busy,
            onRetry = state.list.firstOrNull { it.name == state.resultFor }?.let { a -> { scope.launch { ac.activate(a) }; Unit } },
            onDone = ac::dismissResult,
        )
        else -> {
            if (!online) Text("Collega il PC per usare gli ambienti: li salva e li attiva lui.", color = MaterialTheme.colorScheme.onSurfaceVariant)
            else AmbientiList(state.loaded, state.list, state.busy, onEdit = ac::edit, onActivate = { a -> scope.launch { ac.activate(a) } }, onCapture = { askName = true }, onNew = { ac.edit(null) })
        }
    }

    if (askName) {
        var name by remember { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { askName = false },
            title = { Text("Salva le finestre aperte") },
            text = {
                Column {
                    Text("Il PC salva le app aperte ora e dove sono le finestre. I titoli delle finestre non vengono salvati.",
                        style = MaterialTheme.typography.bodyMedium)
                    OutlinedTextField(name, { name = it.take(60) }, label = { Text("Nome, es. Lavoro") }, singleLine = true,
                        modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
                }
            },
            confirmButton = { Button(onClick = { askName = false; scope.launch { ac.capture(name) } }, enabled = name.isNotBlank()) { Text("Salva") } },
            dismissButton = { TextButton(onClick = { askName = false }) { Text("Annulla") } },
        )
    }

    state.confirm?.let { message ->
        AlertDialog(
            onDismissRequest = { scope.launch { ac.confirm(false) } },
            title = { Text("Confermi?") },
            text = { Text(message) },
            confirmButton = { Button(onClick = { scope.launch { ac.confirm(true) } }) { Text("Attiva") } },
            dismissButton = { TextButton(onClick = { scope.launch { ac.confirm(false) } }) { Text("Annulla") } },
        )
    }
}

@Composable
private fun AmbientiList(
    loaded: Boolean, list: List<Ambiente>, busy: Boolean,
    onEdit: (Ambiente) -> Unit, onActivate: (Ambiente) -> Unit, onCapture: () -> Unit, onNew: () -> Unit,
) {
    if (loaded && list.isEmpty()) Text(
        "Nessun ambiente ancora. Apri le app come ti servono sul PC e salvale qui sotto, oppure creane uno da zero.",
        color = MaterialTheme.colorScheme.onSurfaceVariant,
    )
    list.forEach { a -> AmbienteCard(a, busy, onEdit = { onEdit(a) }, onActivate = { onActivate(a) }) }
    OsActions {
        OutlinedButton(onClick = onCapture, enabled = !busy, modifier = Modifier.weight(1f).heightIn(min = 52.dp)) {
            Text("Salva finestre aperte", textAlign = TextAlign.Center)
        }
        Button(onClick = onNew, enabled = !busy, modifier = Modifier.weight(1f).heightIn(min = 52.dp)) {
            Icon(Icons.Rounded.Add, null, modifier = Modifier.size(18.dp))
            Text("Nuovo ambiente", textAlign = TextAlign.Center, modifier = Modifier.padding(start = 6.dp))
        }
    }
    Text("Puoi anche dirlo ad Aurora: «attiva l'ambiente Lavoro», «salva le finestre come ambiente Studio».",
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
}

/** "4 app · 2 monitor · chiude gaming · volume 40%": what the ambiente does, from its saved data. */
internal fun ambienteDetail(a: Ambiente, macros: List<Macro>): String = buildList {
    add("${a.apps.size} app")
    val monitors = a.apps.mapNotNull { it.window?.monitor?.deviceName }.distinct().size
    if (monitors > 1) add("$monitors monitor")
    a.apps.count { !it.path.isNullOrBlank() }.takeIf { it > 0 }?.let { add(if (it == 1) "1 cartella" else "$it cartelle") }
    if (a.closeGroups.isNotEmpty()) add("chiude " + a.closeGroups.joinToString(", "))
    AmbientiController.volumeOf(a)?.let { add("volume $it%") }
    AmbientiController.macroOf(a)?.let { id -> add("macro " + (macros.firstOrNull { it.id == id || it.name == id }?.name ?: id)) }
}.joinToString(" · ")

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AmbienteCard(a: Ambiente, busy: Boolean, onEdit: () -> Unit, onActivate: () -> Unit) {
    val macros = LocalContainer.current.workspace.current.macros
    PccCard(Modifier.fillMaxWidth()) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(a.name, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.SemiBold)
                Text(ambienteDetail(a, macros), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
            IconButton(onClick = onEdit, enabled = !busy) { Icon(Icons.Rounded.Edit, "Modifica ${a.name}") }
            Button(onClick = onActivate, enabled = !busy, modifier = Modifier.heightIn(min = 44.dp)) { Text("Attiva") }
        }
        if (a.apps.isNotEmpty()) FlowRow(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            a.apps.forEach { app ->
                Text(app.application, style = MaterialTheme.typography.labelMedium,
                    modifier = Modifier.background(MaterialTheme.colorScheme.surfaceContainerHigh, RoundedCornerShape(Tokens.radiusS)).padding(horizontal = 10.dp, vertical = 5.dp))
            }
        }
    }
}

@Composable
private fun ActivationResult(label: String, result: ActionResult, busy: Boolean, onRetry: (() -> Unit)?, onDone: () -> Unit) {
    val steps = AmbientiController.steps(result)
    val done = steps.count { it.ok }
    PccCard(Modifier.fillMaxWidth()) {
        val title = if (steps.isEmpty()) label else "$label: $done passi su ${steps.size}"
        Text(title, style = MaterialTheme.typography.titleMedium, color = if (result.isSuccess && done == steps.size) Tokens.ok else Tokens.warn)
        if (result.message.isNotBlank()) Text(result.message, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        steps.forEach { s ->
            Row(Modifier.padding(vertical = 3.dp), verticalAlignment = Alignment.Top) {
                Icon(if (s.ok) Icons.Rounded.Check else Icons.Rounded.Close, null, tint = if (s.ok) Tokens.ok else Tokens.danger, modifier = Modifier.size(18.dp))
                Column(Modifier.padding(start = 8.dp)) {
                    Text(s.title, style = MaterialTheme.typography.bodyMedium)
                    if (s.message.isNotBlank()) Text(s.message, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
        Row(Modifier.fillMaxWidth().padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            if (onRetry != null && done < steps.size) OutlinedButton(onClick = onRetry, enabled = !busy, modifier = Modifier.weight(1f).heightIn(min = 48.dp)) { Text("Riprova") }
            Button(onClick = onDone, enabled = !busy, modifier = Modifier.weight(1f).heightIn(min = 48.dp)) { Text("Fatto") }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AmbienteEditor(
    a: Ambiente, displays: List<DisplayInfo>, macros: List<Macro>, busy: Boolean,
    onChange: (Ambiente) -> Unit, onCancel: () -> Unit, onSave: () -> Unit, onDelete: () -> Unit,
) {
    var confirmDelete by remember { mutableStateOf(false) }
    Row(verticalAlignment = Alignment.CenterVertically) {
        Text(if (a.id.isEmpty()) "Nuovo ambiente" else "Modifica ambiente", style = MaterialTheme.typography.titleLarge, modifier = Modifier.weight(1f))
        TextButton(onClick = onCancel, enabled = !busy) { Text("Annulla") }
        Button(onClick = onSave, enabled = !busy) { Text("Salva") }
    }
    OutlinedTextField(a.name, { onChange(a.copy(name = it.take(60))) }, label = { Text("Nome") }, singleLine = true, modifier = Modifier.fillMaxWidth())

    HudLabel("App e finestre")
    if (displays.isNotEmpty()) Text(displays.joinToString("  ·  ") { it.label + if (it.scale != 100) " · ${it.scale}%" else "" },
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    a.apps.forEachIndexed { i, app ->
        AppRow(app, displays, onChange = { onChange(a.copy(apps = a.apps.toMutableList().also { l -> l[i] = it })) },
            onRemove = { onChange(a.copy(apps = a.apps.filterIndexed { j, _ -> j != i })) })
    }
    OutlinedButton(onClick = { onChange(a.copy(apps = a.apps + AmbienteApp(""))) }, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) {
        Icon(Icons.Rounded.Add, null, modifier = Modifier.size(18.dp))
        Text("Aggiungi app", modifier = Modifier.padding(start = 6.dp))
    }

    HudLabel("Prima chiudi")
    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        AmbientiController.GROUPS.forEach { g ->
            val on = g in a.closeGroups
            FilterChip(selected = on, onClick = { onChange(a.copy(closeGroups = if (on) a.closeGroups - g else a.closeGroups + g)) }, label = { Text(g) })
        }
    }

    HudLabel("Poi")
    val volume = AmbientiController.volumeOf(a)
    Row(verticalAlignment = Alignment.CenterVertically) {
        Text(if (volume == null) "Volume: non cambiare" else "Volume al $volume%", modifier = Modifier.weight(1f))
        Switch(checked = volume != null, onCheckedChange = { onChange(AmbientiController.withVolume(a, if (it) 40 else null)) })
    }
    if (volume != null) Slider(volume.toFloat(), { onChange(AmbientiController.withVolume(a, it.toInt())) }, valueRange = 0f..100f)

    val macro = AmbientiController.macroOf(a)
    var macroMenu by remember { mutableStateOf(false) }
    Box {
        OutlinedButton(onClick = { macroMenu = true }, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp), enabled = macros.isNotEmpty() || macro != null) {
            Text(when {
                macro != null -> "Macro: " + (macros.firstOrNull { it.id == macro || it.name == macro }?.name ?: macro)
                macros.isEmpty() -> "Nessuna macro: creale in Sezioni"
                else -> "Macro: nessuna"
            })
        }
        DropdownMenu(macroMenu, { macroMenu = false }) {
            DropdownMenuItem(text = { Text("Nessuna") }, onClick = { macroMenu = false; onChange(AmbientiController.withMacro(a, null)) })
            macros.forEach { m -> DropdownMenuItem(text = { Text(m.name) }, onClick = { macroMenu = false; onChange(AmbientiController.withMacro(a, m.id)) }) }
        }
    }
    val others = a.actions.count { it.type != "audio.set_volume" && it.type != "macro.run" }
    if (others > 0) Text("Più $others ${if (others == 1) "altra azione" else "altre azioni"} aggiunte da Aurora: restano come sono.",
        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)

    if (a.id.isNotEmpty()) TextButton(onClick = { confirmDelete = true }, enabled = !busy) {
        Icon(Icons.Rounded.Delete, null, tint = Tokens.danger, modifier = Modifier.size(18.dp))
        Text("Elimina ambiente", color = Tokens.danger, modifier = Modifier.padding(start = 6.dp))
    }

    if (confirmDelete) AlertDialog(
        onDismissRequest = { confirmDelete = false },
        title = { Text("Eliminare «${a.name}»?") },
        text = { Text("L'ambiente sparisce dal PC. App e file non vengono toccati.") },
        confirmButton = { Button(onClick = { confirmDelete = false; onDelete() }) { Text("Elimina") } },
        dismissButton = { TextButton(onClick = { confirmDelete = false }) { Text("Annulla") } },
    )
}

@Composable
private fun AppRow(app: AmbienteApp, displays: List<DisplayInfo>, onChange: (AmbienteApp) -> Unit, onRemove: () -> Unit) {
    var menu by remember { mutableStateOf(false) }
    Column(
        Modifier.fillMaxWidth().background(MaterialTheme.colorScheme.surfaceContainer, RoundedCornerShape(Tokens.radiusS)).padding(10.dp),
        verticalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(app.application, { onChange(app.copy(application = it.take(80))) }, label = { Text("App, es. VS Code") },
                singleLine = true, modifier = Modifier.weight(1f))
            IconButton(onClick = onRemove) { Icon(Icons.Rounded.Close, "Togli l'app") }
        }
        OutlinedTextField(app.path.orEmpty(), { onChange(app.copy(path = it.take(260).ifEmpty { null })) },
            label = { Text("Cartella o file da aprire (facoltativo)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        Box {
            OutlinedButton(onClick = { menu = true }, modifier = Modifier.fillMaxWidth().heightIn(min = 44.dp)) {
                Text(if (app.window == null) "Posizione: non spostare" else describeSpot(app.window, displays), maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            DropdownMenu(menu, { menu = false }) {
                DropdownMenuItem(text = { Text("Non spostare la finestra") }, onClick = { menu = false; onChange(app.copy(window = null)) })
                app.window?.takeIf { SpotPreset.of(it) == null }?.let { saved ->
                    DropdownMenuItem(text = { Text("Come salvata dal PC") }, onClick = { menu = false; onChange(app.copy(window = saved)) })
                }
                displays.forEach { d ->
                    SpotPreset.entries.forEach { p ->
                        DropdownMenuItem(text = { Text("Monitor ${d.number}: ${p.label}") }, onClick = { menu = false; onChange(app.copy(window = p.on(d))) })
                    }
                }
            }
        }
    }
}
