package com.pcc.app.features.jarvis

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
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
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.features.settings.ButtonKind
import com.pcc.app.features.settings.RowDivider
import com.pcc.app.features.settings.SettingsButton
import com.pcc.app.features.settings.SettingsNote
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.jarvis.AuroraPhrase
import com.pcc.core.jarvis.AuroraPhraseActions
import kotlinx.coroutines.launch
import java.util.UUID

/**
 * Impostazioni → Voce e ascolto → Frasi tue: phrases that make Aurora do one fixed thing at once, with no AI
 * ("buonanotte Aurora" → spegni il PC). The list lives on the PC; every change sends the whole list.
 */
@Composable
fun ColumnScope.AuroraPhrasesBlock() {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val connected = connection == ConnectionState.CONNECTED
    val phrases by c.jarvis.phrases.collectAsStateWithLifecycle()
    val workspace by c.workspace.state.collectAsStateWithLifecycle()
    var editing by remember { mutableStateOf<AuroraPhrase?>(null) }
    var busy by remember { mutableStateOf(false) }
    var loaded by remember { mutableStateOf(false) }

    LaunchedEffect(connected) {
        if (!connected) return@LaunchedEffect
        c.agent()?.let { a -> runCatching { a.auroraPhrases() }.onSuccess { c.jarvis.setPhrases(it.phrases); loaded = true } }
    }

    fun save(list: List<AuroraPhrase>, done: String) {
        val a = c.agent() ?: return
        busy = true
        scope.launch {
            runCatching { a.setAuroraPhrases(list) }
                .onSuccess { c.jarvis.setPhrases(it.phrases); editing = null; snackbar.showSnackbar(done) }
                .onFailure { snackbar.showSnackbar("Non salvata: " + (it.message?.substringAfter("error\":\"")?.substringBefore("\"") ?: "errore")) }
            busy = false
        }
    }

    SettingsNote("Una frase tua e Aurora fa subito una cosa, senza AI: niente attesa e niente token. Esempio: «buonanotte Aurora» spegne il PC. " +
        "Il nome si può dire prima o dopo; la frase deve essere esattamente quella.")
    if (!connected) SettingsNote("Collega il PC per vederle e cambiarle: sono salvate lì.")
    phrases.forEachIndexed { i, p ->
        if (i > 0) RowDivider()
        Row(Modifier.fillMaxWidth().padding(start = 14.dp, end = 6.dp, top = 6.dp, bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(p.phrases.joinToString(" · ") { "«$it»" }, style = MaterialTheme.typography.bodyMedium)
                Text(AuroraPhraseActions.summary(p), style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
            }
            TextButton(onClick = { editing = p }, enabled = connected && !busy) { Text("Modifica") }
        }
    }
    if (phrases.isNotEmpty()) RowDivider()
    SettingsButton("Aggiungi una frase", {
        editing = AuroraPhrase(id = UUID.randomUUID().toString().take(8), phrases = emptyList(), action = AuroraPhraseActions.SHUTDOWN)
    }, ButtonKind.PRIMARY, enabled = connected && !busy && (loaded || phrases.isNotEmpty()))

    editing?.let { start ->
        PhraseEditor(
            start = start,
            others = phrases,
            macros = workspace.macros.map { it.name },
            isNew = phrases.none { it.id == start.id },
            busy = busy,
            onDismiss = { editing = null },
            onSave = { p ->
                val list = if (phrases.any { it.id == p.id }) phrases.map { if (it.id == p.id) p else it } else phrases + p
                save(list, "Frase salvata")
            },
            onDelete = { save(phrases.filter { it.id != start.id }, "Frase tolta") },
        )
    }
}

@Composable
private fun PhraseEditor(
    start: AuroraPhrase, others: List<AuroraPhrase>, macros: List<String>, isNew: Boolean, busy: Boolean,
    onDismiss: () -> Unit, onSave: (AuroraPhrase) -> Unit, onDelete: () -> Unit,
) {
    var said by remember { mutableStateOf(start.phrases.joinToString(", ")) }
    var action by remember { mutableStateOf(start.action) }
    var target by remember { mutableStateOf(start.target.orEmpty()) }
    var reply by remember { mutableStateOf(start.reply.orEmpty()) }
    var delay by remember { mutableStateOf(start.delaySeconds.toString()) }
    val entry = AuroraPhrase(
        id = start.id,
        phrases = said.split(',').map { it.trim() }.filter { it.isNotEmpty() }.distinct(),
        action = action,
        target = target.trim().ifEmpty { null }?.takeIf { action == AuroraPhraseActions.MACRO || action == AuroraPhraseActions.OPEN_URL },
        reply = reply.trim().ifEmpty { null },
        delaySeconds = delay.toIntOrNull()?.coerceIn(10, 600) ?: AuroraPhraseActions.DEFAULT_DELAY,
    )
    val problem = AuroraPhraseActions.problem(entry, others)

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(if (isNew) "Nuova frase" else "Modifica frase") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(said, { said = it.take(200) }, Modifier.fillMaxWidth(), label = { Text("Quando dico") },
                    supportingText = { Text("Più modi separati da virgola, es. buonanotte, notte notte") }, singleLine = true)
                Text("Aurora", style = MaterialTheme.typography.labelLarge)
                AuroraPhraseActions.all.forEach { (key, label) ->
                    Row(Modifier.fillMaxWidth().selectable(action == key, onClick = { action = key }, role = Role.RadioButton),
                        verticalAlignment = Alignment.CenterVertically) {
                        RadioButton(action == key, onClick = null)
                        Text(label, Modifier.padding(start = 8.dp), style = MaterialTheme.typography.bodyMedium)
                    }
                }
                when (action) {
                    AuroraPhraseActions.SHUTDOWN, AuroraPhraseActions.RESTART -> OutlinedTextField(delay, { delay = it.filter(Char::isDigit).take(3) }, Modifier.fillMaxWidth(),
                        label = { Text("Dopo quanti secondi") }, singleLine = true, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
                        supportingText = { Text("Da 10 a 600. Intanto puoi dire «Aurora annulla».") })
                    AuroraPhraseActions.MACRO -> if (macros.isEmpty()) Text("Non hai ancora macro: creale in Home e backup.", color = Tokens.warn)
                        else macros.forEach { name ->
                            Row(Modifier.fillMaxWidth().selectable(target == name, onClick = { target = name }, role = Role.RadioButton), verticalAlignment = Alignment.CenterVertically) {
                                RadioButton(target == name, onClick = null)
                                Text(name, Modifier.padding(start = 8.dp), style = MaterialTheme.typography.bodyMedium)
                            }
                        }
                    AuroraPhraseActions.OPEN_URL -> OutlinedTextField(target, { target = it.take(500) }, Modifier.fillMaxWidth(), label = { Text("Indirizzo") },
                        placeholder = { Text("https://…") }, singleLine = true, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri))
                    else -> {}
                }
                OutlinedTextField(reply, { reply = it.take(300) }, Modifier.fillMaxWidth(),
                    label = { Text(if (action == AuroraPhraseActions.SAY) "Cosa risponde" else "Cosa risponde (facoltativo)") },
                    supportingText = { Text(if (action == AuroraPhraseActions.SAY) "Es. «Sogni d'oro»" else "Vuoto: le sue parole di sempre, es. «Buonanotte! Spengo il PC tra 30 secondi…»") })
                problem?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.labelMedium) }
            }
        },
        confirmButton = { TextButton(onClick = { onSave(entry) }, enabled = problem == null && !busy) { Text("Salva") } },
        dismissButton = {
            Row {
                if (!isNew) TextButton(onClick = onDelete, enabled = !busy) { Text("Elimina", color = Tokens.danger) }
                TextButton(onClick = onDismiss) { Text("Annulla") }
            }
        },
    )
}
