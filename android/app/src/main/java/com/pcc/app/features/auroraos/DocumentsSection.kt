package com.pcc.app.features.auroraos

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.InsertDriveFile
import androidx.compose.material.icons.automirrored.rounded.Send
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Cloud
import androidx.compose.material.icons.rounded.Computer
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.commands.DocFormat
import com.pcc.core.commands.DocTab
import com.pcc.core.commands.DocumentsController
import com.pcc.core.commands.DocumentsUiState
import com.pcc.core.commands.LocalModelInfo
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * Documenti in the Aurora OS tab: summary, key data and deadlines, questions, and new documents. The PC reads the file
 * and works on it with its local model; the text goes online only for one request, after the PC's confirmation naming
 * the document and the service. Aurora does the same from plain words: «riassumimi il contratto d'affitto».
 */
@Composable
fun DocumentsSection(online: Boolean) {
    val dc = LocalContainer.current.documents
    val state by dc.state.collectAsStateWithLifecycle()
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    var creating by rememberSaveable { mutableStateOf(false) }

    LaunchedEffect(online) { if (online) { dc.loadModel(); dc.loadFolders(); dc.loadRecent() } }
    LaunchedEffect(state.pickQuery, online) { if (online) { delay(350); dc.findDocuments() } }
    // While the PC downloads the model or is still asking Strata, follow it.
    LaunchedEffect(state.model?.pulling, state.model?.checking, online) {
        while (online && (state.model?.pulling != null || state.model?.checking == true)) { delay(2_000); dc.loadModel() }
    }

    if (!online) {
        Text("Collega il PC: i documenti si leggono e si elaborano lì, non sul telefono.", color = MaterialTheme.colorScheme.onSurfaceVariant)
        return
    }

    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        FilterChip(selected = !creating, onClick = { creating = false }, label = { Text("Analizza") })
        FilterChip(selected = creating, onClick = { creating = true }, label = { Text("Crea") })
    }
    ModelCard(state.model)
    if (state.busy) {
        LinearProgressIndicator(Modifier.fillMaxWidth())
        Text("Ci lavoro sul PC: la prima volta carica il modello, un documento lungo può richiedere alcuni minuti.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
    state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
    state.notice?.let { n ->
        Row(Modifier.fillMaxWidth().background(Tokens.ok.copy(alpha = 0.12f), RoundedCornerShape(Tokens.radiusS)).padding(horizontal = 12.dp, vertical = 6.dp),
            verticalAlignment = Alignment.CenterVertically) {
            Text(n, modifier = Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium)
            IconButton(onClick = dc::dismissNotice) { Icon(Icons.Rounded.Close, "Chiudi") }
        }
    }
    if (state.cloudOffer) CloudOffer(state)

    if (creating) CreateView(state) else AnalyzeWithUpload(state)

    state.confirm?.let { message ->
        val online2 = message.contains("mandare", ignoreCase = true)
        AlertDialog(
            onDismissRequest = { scope.launch { dc.confirm(false) } },
            icon = { Icon(if (online2) Icons.Rounded.Cloud else Icons.AutoMirrored.Rounded.InsertDriveFile, null) },
            title = { Text(if (online2) "Mandare il documento online?" else "Confermi?") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(message)
                    if (online2) Text("Il nome del file e il testo non finiscono nei registri.", style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            },
            confirmButton = { Button(onClick = { scope.launch { dc.confirm(true) } }) { Text(if (online2) "Sì, solo questa volta" else "Sì, procedi") } },
            dismissButton = { TextButton(onClick = { scope.launch { dc.confirm(false) } }) { Text(if (online2) "No, lascialo sul PC" else "Annulla") } },
        )
    }
}

/** Upload and search beside the analysis on wide screens; on a phone they give way to the chosen document. */
@Composable
private fun AnalyzeWithUpload(state: DocumentsUiState) {
    val upload = rememberUploadLaunchers()
    UploadSheet(state)
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        if (maxWidth >= 600.dp) Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
                UploadCard(state, upload)
                DocumentSearch(state)
                RecentUploads(state)
            }
            Column(Modifier.weight(1.3f), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) { AnalyzeView(state) }
        } else Column(verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
            if (state.document == null || state.uploading != null) UploadCard(state, upload)
            if (state.document == null) {
                DocumentSearch(state)
                RecentUploads(state)
            }
            AnalyzeView(state)
        }
    }
}

/** The local model on the PC (Ollama or Strata): ready, missing, downloading, and the choice of another one. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ModelCard(model: LocalModelInfo?) {
    val dc = LocalContainer.current.documents
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    var choosing by rememberSaveable { mutableStateOf(false) }
    if (model == null) return
    if (model.ready && model.pulling == null && !choosing) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Rounded.Computer, null, tint = Tokens.ok, modifier = Modifier.size(16.dp))
            Text("Modello locale ${model.label} pronto: si carica quando serve e lascia la memoria 2 minuti dopo l'uso",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(1f).padding(start = 6.dp))
            TextButton(onClick = { choosing = true }) { Text("Cambia") }
        }
        return
    }
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    PccCard(Modifier.fillMaxWidth()) {
        Text("Modello locale per i documenti", style = MaterialTheme.typography.titleMedium)
        when {
            model.pulling != null -> {
                Text("Scarico ${model.labelOf(model.pulling!!)} sul PC… ${model.pullPercent ?: 0}%", style = MaterialTheme.typography.bodyMedium)
                LinearProgressIndicator(progress = { (model.pullPercent ?: 0) / 100f }, modifier = Modifier.fillMaxWidth().padding(top = 6.dp))
            }
            model.ready -> Text("In uso: ${model.label}. Toccane un altro per cambiare.", style = MaterialTheme.typography.bodyMedium, color = muted)
            model.checking -> {
                Text("Controllo ${model.label} sul PC…", style = MaterialTheme.typography.bodyMedium, color = muted)
                LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 6.dp))
            }
            model.strata && model.state == "notInstalled" -> {
                Text("L'app di Strata non basta: ad Aurora serve anche Strata Terminal, che usa lo stesso modello già scaricato. Sul PC apri PowerShell, " +
                    "incolla questo comando e premi Invio:", style = MaterialTheme.typography.bodyMedium, color = muted)
                model.installCommand?.let {
                    SelectionContainer { Text(it, style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 6.dp)) }
                }
            }
            model.strata -> Text(model.detail ?: "Strata c'è, ma non trova il modello: scaricalo dall'app di Strata sul PC.", style = MaterialTheme.typography.bodyMedium, color = muted)
            model.state == "notInstalled" -> Text("Sul PC manca Ollama, il programma gratuito che fa girare il modello in locale. Senza, i documenti non si possono " +
                "analizzare se non mandandoli online (te lo chiedo ogni volta).", style = MaterialTheme.typography.bodyMedium, color = muted)
            else -> Text("Ollama c'è, manca il modello. Resta in memoria solo mentre lavora.", style = MaterialTheme.typography.bodyMedium, color = muted)
        }
        if (model.pulling == null && !model.checking) {
            model.suggested.forEach { s ->
                val pick = { choosing = false; scope.launch { dc.chooseModel(s.name) }; Unit }
                Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable(onClick = pick), verticalAlignment = Alignment.CenterVertically) {
                    RadioButton(selected = model.model == s.name, onClick = pick)
                    Column(Modifier.weight(1f)) {
                        Text("${s.label} · ${s.size}", style = MaterialTheme.typography.bodyLarge)
                        Text(s.note, style = MaterialTheme.typography.bodySmall, color = muted)
                    }
                }
            }
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 6.dp)) {
                when {
                    model.ready -> TextButton(onClick = { choosing = false }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Chiudi") }
                    model.state == "notInstalled" -> {
                        Button(onClick = { scope.launch { dc.installOllama() } }, modifier = Modifier.heightIn(min = 48.dp)) { Text(if (model.strata) "Apri la pagina di Strata sul PC" else "Apri il download sul PC") }
                        OutlinedButton(onClick = { scope.launch { dc.loadModel() } }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Ricontrolla") }
                    }
                    model.strata -> OutlinedButton(onClick = { scope.launch { dc.loadModel() } }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Ricontrolla") }
                    else -> Button(onClick = { scope.launch { dc.downloadModel() } }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Scarica ${model.label}") }
                }
            }
        }
        model.pullError?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodySmall, modifier = Modifier.padding(top = 6.dp)) }
    }
}

@Composable
private fun CloudOffer(state: DocumentsUiState) {
    val dc = LocalContainer.current.documents
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    PccCard(Modifier.fillMaxWidth()) {
        Text("Il documento è rimasto sul PC", style = MaterialTheme.typography.titleMedium)
        Text("Sul PC non c'è ancora il modello locale. Puoi installarlo qui sopra, oppure mandare il testo al servizio AI online solo per questa richiesta: " +
            "il PC ti chiede conferma dicendo quale documento e a chi.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        OutlinedButton(onClick = { scope.launch { dc.useCloudOnce() } }, enabled = !state.busy, modifier = Modifier.padding(top = 8.dp).heightIn(min = 48.dp)) {
            Icon(Icons.Rounded.Cloud, null, modifier = Modifier.size(18.dp))
            Text("Usa il servizio online, solo questa volta", modifier = Modifier.padding(start = 6.dp))
        }
    }
}

/** Where the work was done: on this PC, or online for this request only. */
@Composable
private fun WhereLine(state: DocumentsUiState) {
    val used = state.usedBy ?: return
    Row(verticalAlignment = Alignment.CenterVertically) {
        Icon(if (used.local) Icons.Rounded.Computer else Icons.Rounded.Cloud, null, tint = if (used.local) Tokens.ok else Tokens.warn, modifier = Modifier.size(16.dp))
        Text(if (used.local) "Letto ed elaborato su questo PC (${used.name})" else "Elaborato da ${used.name} solo per questa richiesta",
            style = MaterialTheme.typography.bodySmall, color = if (used.local) Tokens.ok else Tokens.warn, modifier = Modifier.padding(start = 6.dp))
    }
}

@Composable
private fun ChosenDocument(state: DocumentsUiState) {
    val dc = LocalContainer.current.documents
    val doc = state.document
    if (doc != null) {
        PccCard(Modifier.fillMaxWidth()) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.AutoMirrored.Rounded.InsertDriveFile, null, tint = Tokens.cyan, modifier = Modifier.size(22.dp))
                Column(Modifier.weight(1f).padding(start = 12.dp)) {
                    Text(doc.name, style = MaterialTheme.typography.bodyLarge, fontWeight = FontWeight.Medium, maxLines = 2, overflow = TextOverflow.Ellipsis)
                    Text(doc.place, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                TextButton(onClick = { dc.choose(null) }) { Text("Cambia") }
            }
        }
    }
}

@Composable
private fun DocumentSearch(state: DocumentsUiState) {
    val dc = LocalContainer.current.documents
    OutlinedTextField(
        value = state.pickQuery, onValueChange = dc::setPickQuery, modifier = Modifier.fillMaxWidth(), singleLine = true,
        placeholder = { Text("Cerca il documento, es. «contratto affitto»") },
        leadingIcon = { Icon(Icons.Rounded.Search, null, tint = Tokens.violetLight) },
        shape = RoundedCornerShape(Tokens.radiusM),
    )
    state.pickResults.forEach { f ->
        Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).clickable { dc.choose(f) }.padding(horizontal = 4.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.AutoMirrored.Rounded.InsertDriveFile, null, tint = Tokens.cyan, modifier = Modifier.size(18.dp))
            Column(Modifier.weight(1f).padding(start = 10.dp)) {
                Text(f.name, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(f.place, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
    if (state.pickQuery.isNotBlank() && state.pickResults.isEmpty())
        Text("Nessun documento leggibile trovato nelle cartelle autorizzate (le immagini e le scansioni non si leggono).",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AnalyzeView(state: DocumentsUiState) {
    val dc = LocalContainer.current.documents
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    // Also after a proposal made online (when the local model is missing): the projects to choose from.
    LaunchedEffect(state.proposal != null) { if (state.proposal != null && state.projects.isEmpty()) dc.loadProjects() }
    ChosenDocument(state)
    if (state.document == null) {
        Text("Puoi anche chiederlo ad Aurora: «riassumimi il contratto d'affitto», «che scadenze ha la polizza?».",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        return
    }
    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        DocTab.entries.forEach { t -> FilterChip(selected = state.tab == t, onClick = { dc.setTab(t) }, label = { Text(t.label) }) }
    }
    WhereLine(state)
    when (state.tab) {
        DocTab.SUMMARY -> PccCard(Modifier.fillMaxWidth()) {
            val picture = state.document?.picture == true
            HudLabel(if (picture) "Cosa si vede" else "Riassunto")
            if (state.summary == null) Text(if (picture) "Il PC guarda l'immagine con il modello locale: non va mai online." else "Il PC legge il documento e lo riassume con il modello locale.", style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant)
            else Text(state.summary!!, style = MaterialTheme.typography.bodyMedium)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 8.dp)) {
                Button(onClick = { scope.launch { dc.summarize() } }, enabled = !state.busy, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(if (picture) { if (state.summary == null) "Descrivi" else "Descrivi di nuovo" } else if (state.summary == null) "Riassumi" else "Rifai il riassunto")
                }
                if (state.summary != null) OutlinedButton(onClick = { scope.launch { dc.remember() } }, enabled = !state.busy,
                    modifier = Modifier.heightIn(min = 48.dp)) { Text("Salva in Memoria") }
            }
        }
        DocTab.DATA -> PccCard(Modifier.fillMaxWidth()) {
            HudLabel(if (state.extracted) "Dati trovati · controllali" else "Dati e scadenze")
            if (state.extracted && state.fields.isEmpty() && state.dates.isEmpty())
                Text("Non ho trovato dati o scadenze chiari.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            state.fields.forEach { f -> KeyValue(f.label, f.value) }
            state.dates.forEach { d -> KeyValue(d.what.ifBlank { "Data" }, DocumentsController.italianDate(d.date)) }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 8.dp)) {
                Button(onClick = { scope.launch { dc.extract() } }, enabled = !state.busy, modifier = Modifier.heightIn(min = 48.dp)) {
                    Text(if (state.extracted) "Rileggi" else "Trova dati e scadenze")
                }
                if (state.dates.isNotEmpty()) OutlinedButton(onClick = { scope.launch { dc.addDatesToCalendar() } }, enabled = !state.busy,
                    modifier = Modifier.heightIn(min = 48.dp)) { Text("Aggiungi le scadenze al calendario") }
            }
            if (state.fields.isNotEmpty() || state.dates.isNotEmpty()) TextButton(onClick = { scope.launch { dc.remember() } }, enabled = !state.busy) {
                Text("Salva i dati in Memoria")
            }
            if (state.dates.isNotEmpty()) Text("Ogni scadenza diventa un evento di tutto il giorno nel tuo Google Calendar (serve Google collegato ad Aurora).",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 4.dp))
        }
        DocTab.TASKS -> PccCard(Modifier.fillMaxWidth()) {
            HudLabel(if (state.proposal == null) "Attività dal documento" else "Attività trovate · scegli quali aggiungere")
            val proposal = state.proposal
            if (proposal == null) {
                Text("Il PC cerca nel documento le cose da fare (compilare, inviare, pagare…) con le loro date. Niente viene aggiunto finché non scegli.",
                    style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                Button(onClick = { scope.launch { dc.proposeTasks() } }, enabled = !state.busy, modifier = Modifier.padding(top = 8.dp).heightIn(min = 48.dp)) {
                    Text("Trova le attività")
                }
            } else if (proposal.isEmpty()) {
                Text("Non ho trovato cose da fare in questo documento.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            } else {
                proposal.forEachIndexed { i, t ->
                    Row(Modifier.fillMaxWidth().clickable { dc.toggleProposed(i) }.heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
                        androidx.compose.material3.Checkbox(checked = t.chosen, onCheckedChange = { dc.toggleProposed(i) })
                        Column(Modifier.weight(1f)) {
                            Text(t.title, style = MaterialTheme.typography.bodyLarge)
                            Text(t.due?.let { "entro il " + DocumentsController.italianDate(it) } ?: "senza scadenza",
                                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
                HudLabel("In quale progetto")
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    state.projects.forEach { p -> FilterChip(selected = state.targetProject == p.id, onClick = { dc.setTargetProject(p.id) }, label = { Text(p.name) }) }
                    FilterChip(selected = state.targetProject == null, onClick = { dc.setTargetProject(null) }, label = { Text("Nuovo progetto") })
                }
                if (state.targetProject == null) OutlinedTextField(state.newProject, dc::setNewProject, label = { Text("Nome del nuovo progetto") },
                    singleLine = true, modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(Tokens.radiusM))
                val n = proposal.count { it.chosen }
                Button(onClick = { scope.launch { dc.addProposed() } }, enabled = !state.busy && n > 0, modifier = Modifier.padding(top = 8.dp).heightIn(min = 48.dp)) {
                    Text(if (n == 0) "Scegli almeno un'attività" else "Aggiungi $n attività")
                }
            }
        }
        DocTab.ASK -> PccCard(Modifier.fillMaxWidth()) {
            HudLabel("Domanda")
            state.answers.forEach { a ->
                Text("Tu: ${a.question}", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                Text("Aurora: ${a.answer}", style = MaterialTheme.typography.bodyMedium, modifier = Modifier.padding(bottom = 8.dp))
            }
            Row(verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(
                    value = state.question, onValueChange = dc::setQuestion, modifier = Modifier.weight(1f), singleLine = true,
                    placeholder = { Text("Es. «entro quando devo mandare la disdetta?»") },
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
                    keyboardActions = KeyboardActions(onSend = { scope.launch { dc.ask() } }),
                    shape = RoundedCornerShape(Tokens.radiusM),
                )
                IconButton(onClick = { scope.launch { dc.ask() } }, enabled = !state.busy && state.question.isNotBlank()) {
                    Icon(Icons.AutoMirrored.Rounded.Send, "Chiedi", tint = Tokens.violetLight)
                }
            }
            Text("Risponde solo con quello che c'è scritto nel documento.", style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 4.dp))
        }
    }
}

@Composable
private fun KeyValue(k: String, v: String) {
    Row(Modifier.fillMaxWidth().padding(vertical = 3.dp)) {
        Text(k, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(0.38f))
        Text(v, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(0.62f))
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun CreateView(state: DocumentsUiState) {
    val dc = LocalContainer.current.documents
    val scope = LocalContainer.current.scope // a request goes on if the screen is left
    PccCard(Modifier.fillMaxWidth()) {
        HudLabel("Nuovo documento")
        OutlinedTextField(
            value = state.request, onValueChange = dc::setRequest, modifier = Modifier.fillMaxWidth(), minLines = 2,
            placeholder = { Text("Cosa ti serve? Es. «lettera di disdetta del contratto d'affitto»") }, shape = RoundedCornerShape(Tokens.radiusM),
        )
        state.document?.let { d ->
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 4.dp)) {
                Text("Basati su «${d.name}»", style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f), maxLines = 2, overflow = TextOverflow.Ellipsis)
                Switch(checked = state.basedOnDocument, onCheckedChange = dc::setBasedOnDocument)
            }
        }
        Button(onClick = { scope.launch { dc.draft() } }, enabled = !state.busy && state.request.isNotBlank(), modifier = Modifier.padding(top = 8.dp).heightIn(min = 48.dp)) {
            Text("Scrivi la bozza")
        }
    }
    WhereLine(state)
    PccCard(Modifier.fillMaxWidth()) {
        HudLabel("Testo · puoi correggerlo o scriverlo tu")
        OutlinedTextField(value = state.draftTitle, onValueChange = dc::setDraftTitle, modifier = Modifier.fillMaxWidth(), singleLine = true,
            label = { Text("Titolo (anche nome del file)") }, shape = RoundedCornerShape(Tokens.radiusM))
        OutlinedTextField(value = state.draftText, onValueChange = dc::setDraftText, modifier = Modifier.fillMaxWidth().padding(top = 6.dp), minLines = 6,
            label = { Text("Testo") }, shape = RoundedCornerShape(Tokens.radiusM))

        HudLabel("Formato e posto")
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            DocFormat.entries.forEach { f -> FilterChip(selected = state.format == f, onClick = { dc.setFormat(f) }, label = { Text(f.label) }) }
        }
        if (state.folders.isEmpty()) Text("Nessuna cartella autorizzata: aggiungine una in File → Cartelle autorizzate.",
            style = MaterialTheme.typography.bodySmall, color = Tokens.warn)
        else FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            state.folders.forEach { f -> FilterChip(selected = state.folder == f.name, onClick = { dc.setFolder(f.name) }, label = { Text(f.name) }) }
        }
        OutlinedTextField(value = state.subfolder, onValueChange = dc::setSubfolder, modifier = Modifier.fillMaxWidth().padding(top = 6.dp), singleLine = true,
            label = { Text("Sottocartella (facoltativa)") }, placeholder = { Text("Es. Casa/2026") }, shape = RoundedCornerShape(Tokens.radiusM))
        Text("Andrà in ${DocumentsController.place(state.folder.ifBlank { "…" }, state.subfolder).replace("/", " › ")}. Non sovrascrive mai un file esistente.",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 8.dp)) {
            Button(onClick = { scope.launch { dc.save() } }, enabled = !state.busy && state.draftTitle.isNotBlank() && state.draftText.isNotBlank() && state.folder.isNotBlank(),
                modifier = Modifier.heightIn(min = 48.dp)) { Text("Salva sul PC") }
            if (state.draftText.isNotBlank()) TextButton(onClick = dc::discardDraft, modifier = Modifier.heightIn(min = 48.dp)) { Text("Svuota") }
        }
    }
}
