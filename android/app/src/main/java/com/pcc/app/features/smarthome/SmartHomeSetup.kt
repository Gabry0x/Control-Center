package com.pcc.app.features.smarthome

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material.icons.rounded.ExpandLess
import androidx.compose.material.icons.rounded.ExpandMore
import androidx.compose.material.icons.rounded.Lightbulb
import androidx.compose.material.icons.rounded.Power
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.SettingsRemote
import androidx.compose.material.icons.rounded.WarningAmber
import androidx.compose.material.icons.rounded.WbIncandescent
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.AlertDialog
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.components.StatusPill
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.smarthome.SmartAccounts
import com.pcc.core.smarthome.SmartDevice
import com.pcc.core.smarthome.SmartHome
import com.pcc.core.smarthome.SmartSetup
import com.pcc.core.smarthome.SmartSyncResult

/*
 * The pieces of Settings → Casa smart, without any agent call: SmartHomeScreen wires them to the PC. Kept free of
 * Android APIs so the ui-tests module can render them on the desktop.
 */

/** Back arrow + title, with an optional small label above ("Passo 1 di 2"). */
@Composable
internal fun SetupHeader(title: String, onBack: () -> Unit, step: String? = null) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Indietro") }
        Column {
            step?.let { Text(it.uppercase(), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
            Text(title, style = MaterialTheme.typography.titleLarge, color = MaterialTheme.colorScheme.onSurface)
        }
    }
}

@Composable
private fun Hint(text: String, color: Color = MaterialTheme.colorScheme.onSurfaceVariant) =
    Text(text, style = MaterialTheme.typography.bodySmall, color = color)

/** Home of the screen: linked accounts, the "Aggiungi dispositivi" button, devices by room, advanced options. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun SmartHomeOverview(
    devices: List<SmartDevice>?, accounts: SmartAccounts?, refreshing: Boolean, error: String?,
    onAdd: () -> Unit, onRefresh: () -> Unit, onRetryStates: () -> Unit,
    onEdit: (SmartDevice) -> Unit, onRemove: (SmartDevice) -> Unit, onLearn: (SmartDevice) -> Unit,
    onDeleteButton: (SmartDevice, String) -> Unit,
    advancedOpen: Boolean, onToggleAdvanced: () -> Unit,
    phoneLinked: Boolean? = null, onLinkPhone: () -> Unit = {}, onUnlinkPhone: () -> Unit = {},
    advanced: @Composable () -> Unit,
) {
    // This phone's own Smart Life login: lights and plugs without the PC, at home or away.
    if (phoneLinked != null) PccCard(Modifier.border(1.dp, if (phoneLinked) Color.Transparent else Tokens.warn.copy(alpha = 0.6f), RoundedCornerShape(Tokens.radiusL))) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("SMART LIFE SU QUESTO TELEFONO", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(1f))
            StatusPill(if (phoneLinked) "Collegato" else "Non collegato", if (phoneLinked) Tokens.ok else Tokens.warn)
        }
        Spacer(Modifier.height(6.dp))
        Hint(if (phoneLinked) "Luci e prese Smart Life passano da internet: funzionano anche fuori casa e con il PC spento."
            else "Collegalo per comandare luci e prese Smart Life da ovunque, anche con il PC spento. Basta farlo una volta.")
        Spacer(Modifier.height(8.dp))
        if (phoneLinked) TextButton(onClick = onUnlinkPhone) { Text("Scollega da questo telefono") }
        else Button(onClick = onLinkPhone, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("Collega Smart Life su questo telefono") }
    }
    PccCard {
        Text("ACCOUNT COLLEGATI", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.height(8.dp))
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            val acc = accounts
            StatusPill("Smart Life" + if (acc?.smartLife?.configured == true) "" else ": no", if (acc?.smartLife?.configured == true) Tokens.ok else Tokens.muted)
            StatusPill("Tapo" + if (acc?.tapo?.configured == true) "" else ": no", if (acc?.tapo?.configured == true) Tokens.ok else Tokens.muted)
        }
        Spacer(Modifier.height(6.dp))
        Hint("Broadlink, Magic Home e Surplife non hanno bisogno di account.")
        Spacer(Modifier.height(8.dp))
        val count = devices?.size
        Hint(when {
            error != null -> SmartSetup.explain(error)
            count == null -> "Leggo i dispositivi dal PC…"
            count == 0 -> "Nessun dispositivo ancora. Tocca Aggiungi dispositivi: ti guido io."
            count == 1 -> "1 dispositivo"
            else -> "$count dispositivi"
        }, if (error != null) Tokens.warn else MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.height(12.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            Button(onClick = onAdd, modifier = Modifier.weight(1f).heightIn(min = 48.dp)) {
                Icon(Icons.Rounded.Add, null, Modifier.size(18.dp)); Spacer(Modifier.width(8.dp)); Text("Aggiungi dispositivi")
            }
            OutlinedButton(onClick = onRefresh, enabled = !refreshing, modifier = Modifier.heightIn(min = 48.dp)) {
                if (refreshing) CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp) else Icon(Icons.Rounded.Refresh, null, Modifier.size(18.dp))
                Spacer(Modifier.width(6.dp)); Text("Aggiorna")
            }
        }
        Hint("Aggiorna rilegge gli account e la rete: aggiunge i nuovi e corregge gli indirizzi cambiati.")
    }

    devices?.let { list ->
        SmartSetup.byRoom(list).forEach { (room, inRoom) ->
            Text(room.uppercase(), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.padding(top = 4.dp, start = 4.dp))
            PccCard {
                inRoom.forEachIndexed { i, d ->
                    DeviceRow(d, onEdit = { onEdit(d) }, onRemove = { onRemove(d) }, onLearn = { onLearn(d) }, onRetry = onRetryStates, onDeleteButton = { b -> onDeleteButton(d, b) })
                    if (i < inRoom.lastIndex) Box(Modifier.fillMaxWidth().height(1.dp).background(MaterialTheme.colorScheme.outlineVariant))
                }
            }
        }
    }

    TextButton(onClick = onToggleAdvanced, modifier = Modifier.heightIn(min = 48.dp)) {
        Icon(if (advancedOpen) Icons.Rounded.ExpandLess else Icons.Rounded.ExpandMore, null)
        Spacer(Modifier.width(8.dp))
        Text("Opzioni avanzate (IP a mano, progetto Tuya IoT, scollega account)")
    }
    if (advancedOpen) advanced()
}

private fun kindIcon(d: SmartDevice): ImageVector = when (d.kind) {
    SmartHome.REMOTE -> Icons.Rounded.SettingsRemote
    SmartHome.PLUG -> Icons.Rounded.Power
    else -> Icons.Rounded.Lightbulb
}

/** One device: name, kind · brand, plain state; problems say why and offer Riprova. */
@Composable
internal fun DeviceRow(d: SmartDevice, onEdit: () -> Unit, onRemove: () -> Unit, onLearn: () -> Unit, onRetry: () -> Unit, onDeleteButton: (String) -> Unit = {}) {
    val state = SmartSetup.stateLabel(d)
    Column(Modifier.fillMaxWidth().padding(vertical = 6.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(kindIcon(d), null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(20.dp))
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(d.name, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                val detail = if (d.kind == SmartHome.REMOTE) "${d.buttons.size} tasti" else SmartHome.kindLabel(d.kind)
                Text("$detail · ${SmartHome.providerLabel(d.provider)}", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 1, overflow = TextOverflow.Ellipsis)
                state?.let { (label, bad) ->
                    StatusPill(label, if (bad) Tokens.warn else if (label == "Spenta") Tokens.muted else Tokens.ok, Modifier.padding(top = 4.dp))
                }
            }
            IconButton(onClick = onEdit) { Icon(Icons.Rounded.Edit, "Modifica ${d.name}") }
            IconButton(onClick = onRemove) { Icon(Icons.Rounded.Delete, "Rimuovi ${d.name}") }
        }
        if (state?.second == true) {
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(start = 32.dp)) {
                Text(
                    if (d.provider == "tuya" && !d.hasLocalKey) SmartSetup.missingText(SmartSetup.Missing.SMART_LIFE) else SmartSetup.explain(d.state?.error, d.provider),
                    style = MaterialTheme.typography.bodySmall, color = Tokens.warn, modifier = Modifier.weight(1f),
                )
                TextButton(onClick = onRetry) { Text("Riprova") }
            }
        }
        if (d.kind == SmartHome.REMOTE) {
            Row(Modifier.padding(start = 32.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(d.buttons.joinToString { it.name + if (it.signal == "rf") " (RF)" else "" }.ifEmpty { "Nessun tasto ancora" },
                    style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(1f),
                    maxLines = 2, overflow = TextOverflow.Ellipsis)
                if (d.buttons.isNotEmpty()) {
                    var deleting by remember { mutableStateOf(false) }
                    TextButton(onClick = { deleting = true }) { Text("Elimina") }
                    if (deleting) AlertDialog(onDismissRequest = { deleting = false }, title = { Text("Elimina un tasto") },
                        text = { Column { d.buttons.forEach { b -> TextButton(onClick = { deleting = false; onDeleteButton(b.name) }) { Text(b.name) } } } },
                        confirmButton = { TextButton(onClick = { deleting = false }) { Text("Chiudi") } })
                }
                TextButton(onClick = onLearn) { Text("Impara tasto") }
            }
        }
    }
}

private fun sourceIcon(s: SmartSetup.Source): ImageVector = when (s) {
    SmartSetup.Source.SMART_LIFE -> Icons.Rounded.WbIncandescent
    SmartSetup.Source.TAPO -> Icons.Rounded.Power
    SmartSetup.Source.BROADLINK -> Icons.Rounded.SettingsRemote
    SmartSetup.Source.MAGIC_HOME, SmartSetup.Source.SURPLIFE -> Icons.Rounded.Lightbulb
    SmartSetup.Source.ALL -> Icons.Rounded.Search
}

/** Step 1: which app the devices use today. */
@Composable
internal fun ChooseSourceStep(accounts: SmartAccounts?, onBack: () -> Unit, onPick: (SmartSetup.Source) -> Unit) {
    SetupHeader("Cosa vuoi collegare?", onBack, step = "Passo 1 di 2")
    Hint("Scegli l'app che usi oggi per comandarli. Al resto pensa il PC.")
    SmartSetup.Source.entries.filter { it != SmartSetup.Source.ALL }.forEach { s ->
        val linked = when (s) {
            SmartSetup.Source.SMART_LIFE -> accounts?.smartLife?.configured == true
            SmartSetup.Source.TAPO -> accounts?.tapo?.configured == true
            else -> false
        }
        PccCard(Modifier.clickable { onPick(s) }) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(44.dp).clip(RoundedCornerShape(10.dp)).background(MaterialTheme.colorScheme.primary.copy(alpha = 0.16f)), contentAlignment = Alignment.Center) {
                    Icon(sourceIcon(s), null, tint = MaterialTheme.colorScheme.primary)
                }
                Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f)) {
                    Text(s.title, style = MaterialTheme.typography.titleMedium)
                    Hint(if (linked) "Già collegato: tocca per cercare i nuovi" else s.hint)
                }
                if (linked) StatusPill("Collegato", Tokens.ok)
            }
        }
    }
    OutlinedButton(onClick = { onPick(SmartSetup.Source.ALL) }, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) {
        Icon(Icons.Rounded.Search, null, Modifier.size(18.dp)); Spacer(Modifier.width(8.dp)); Text("Non lo so: cerca tutto in rete")
    }
    Text("Password e chiavi restano sul PC, cifrate. Il telefono non le conserva.", style = MaterialTheme.typography.labelSmall,
        color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.fillMaxWidth())
}

@Composable
private fun StepBadge(n: Int, done: Boolean, active: Boolean) {
    Box(
        Modifier.size(26.dp).clip(CircleShape).background(when { done -> Tokens.ok.copy(alpha = 0.18f); active -> MaterialTheme.colorScheme.primary; else -> MaterialTheme.colorScheme.surfaceVariant }),
        contentAlignment = Alignment.Center,
    ) {
        if (done) Icon(Icons.Rounded.Check, "Fatto", tint = Tokens.ok, modifier = Modifier.size(16.dp))
        else Text("$n", style = MaterialTheme.typography.labelMedium, color = if (active) MaterialTheme.colorScheme.onPrimary else MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

/** State of the Smart Life step, owned by the screen. */
internal data class SmartLifeUi(
    val userCode: String = "", val waiting: Boolean = false, val qr: ImageBitmap? = null, val shownOnPc: Boolean = false,
    val secondsLeft: Int? = null, val busy: String? = null,
)

/** Step 2 for Smart Life: User Code, then the QR shown on the PC; the search starts by itself after the OK. */
@Composable
internal fun SmartLifeStep(
    linked: Boolean, ui: SmartLifeUi, onBack: () -> Unit, onUserCode: (String) -> Unit, onPaste: () -> Unit,
    onShowQr: () -> Unit, onSearch: () -> Unit, onAdvanced: () -> Unit, forPhone: Boolean = false,
    onSaveQr: () -> Unit = {}, onShareQr: () -> Unit = {},
) {
    SetupHeader(if (forPhone) "Smart Life su questo telefono" else "Collega Smart Life", onBack, step = if (forPhone) null else "Passo 2 di 2")
    ui.busy?.let { BusyCard(it) }
    if (linked && ui.busy == null) {
        PccCard {
            Row(verticalAlignment = Alignment.CenterVertically) {
                StepBadge(1, done = true, active = false); Spacer(Modifier.width(10.dp))
                Text(if (forPhone) "Collegato su questo telefono" else "Smart Life è già collegato", style = MaterialTheme.typography.titleMedium)
            }
            Spacer(Modifier.height(8.dp))
            Hint(if (forPhone) "Luci e prese Smart Life ora passano da internet: funzionano fuori casa e con il PC spento."
                else "Cerco i dispositivi del tuo account in rete e aggiungo quelli nuovi.")
            Spacer(Modifier.height(12.dp))
            Button(onClick = onSearch, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text(if (forPhone) "Fatto" else "Cerca i dispositivi") }
        }
        return
    }
    if (ui.busy != null) return
    val codeOk = ui.userCode.length >= 4
    PccCard {
        Row(verticalAlignment = Alignment.CenterVertically) { StepBadge(1, done = codeOk && ui.waiting, active = !ui.waiting); Spacer(Modifier.width(10.dp)); Text("Codice utente", style = MaterialTheme.typography.titleMedium) }
        Spacer(Modifier.height(6.dp))
        Hint("Nell'app Smart Life: Io → ingranaggio in alto → Account e sicurezza → User Code. Copialo e tocca Incolla.")
        Spacer(Modifier.height(8.dp))
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedTextField(ui.userCode, onUserCode, label = { Text("User Code") }, singleLine = true, enabled = !ui.waiting, modifier = Modifier.weight(1f))
            OutlinedButton(onClick = onPaste, enabled = !ui.waiting, modifier = Modifier.heightIn(min = 48.dp)) { Text("Incolla") }
        }
    }
    PccCard(Modifier.border(1.dp, if (codeOk) MaterialTheme.colorScheme.primary else Color.Transparent, RoundedCornerShape(Tokens.radiusL))) {
        Row(verticalAlignment = Alignment.CenterVertically) { StepBadge(2, done = false, active = codeOk); Spacer(Modifier.width(10.dp)); Text("Inquadra il QR", style = MaterialTheme.typography.titleMedium) }
        Spacer(Modifier.height(6.dp))
        if (!ui.waiting) {
            Hint(if (forPhone) "Tocca Mostra QR: se il PC è acceso si apre anche sul suo schermo, altrimenti salvalo o invialo a un altro schermo. Nell'app Smart Life tocca l'icona di scansione in alto a destra e conferma."
                else "Tocca Mostra QR: si apre sullo schermo del PC. Poi nell'app Smart Life tocca l'icona di scansione in alto a destra e conferma.")
            Spacer(Modifier.height(10.dp))
            Button(onClick = onShowQr, enabled = codeOk, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("Mostra QR") }
        } else {
            Hint(if (ui.shownOnPc) "Il QR è aperto sullo schermo del PC. Nell'app Smart Life tocca l'icona di scansione in alto a destra e conferma."
                else "Apri questo QR su un altro schermo (o salvalo come immagine), inquadralo con l'app Smart Life e conferma.")
            Spacer(Modifier.height(10.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                ui.qr?.let { img -> Image(img, "QR Smart Life", Modifier.size(128.dp).clip(RoundedCornerShape(10.dp)).background(Color.White).padding(8.dp)) }
                Spacer(Modifier.width(14.dp))
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    StatusPill("In attesa della conferma", Tokens.cyan)
                    ui.secondsLeft?.let { s -> Hint("Scade tra %d:%02d".format(s / 60, s % 60)) }
                }
            }
            Spacer(Modifier.height(14.dp))
            Text("Hai solo questo telefono?", style = MaterialTheme.typography.titleSmall)
            Spacer(Modifier.height(4.dp))
            Hint("Invia il QR a un PC, una TV o a chiunque abbia uno schermo e inquadralo da lì. Oppure salvalo: se lo scanner di Smart Life mostra l'icona della galleria, scegli l'immagine.")
            Spacer(Modifier.height(8.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(onClick = onShareQr, modifier = Modifier.weight(1f).heightIn(min = 48.dp)) { Text("Invia QR") }
                OutlinedButton(onClick = onSaveQr, modifier = Modifier.weight(1f).heightIn(min = 48.dp)) { Text("Salva QR") }
            }
        }
    }
    PccCard {
        Text("POI, DA SOLO", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Spacer(Modifier.height(4.dp))
        Hint(if (forPhone) "Il telefono legge luci e prese dal tuo account e le comanda via internet. Il PC non serve."
            else "Leggo i tuoi dispositivi dall'account, li cerco in rete e li aggiungo. Non devi scrivere IP o chiavi.")
    }
    if (!forPhone) TextButton(onClick = onAdvanced) { Text("Non funziona? Usa un progetto Tuya IoT (opzioni avanzate)") }
}

/** Step 2 for Tapo: the app's email and password, stored encrypted on the PC. */
@Composable
internal fun TapoStep(
    linkedEmail: String?, email: String, password: String, busy: String?, onBack: () -> Unit,
    onEmail: (String) -> Unit, onPassword: (String) -> Unit, onSave: () -> Unit, onSearch: () -> Unit,
) {
    SetupHeader("Collega Tapo", onBack, step = "Passo 2 di 2")
    busy?.let { BusyCard(it); return }
    if (linkedEmail != null) PccCard {
        Row(verticalAlignment = Alignment.CenterVertically) { StepBadge(1, done = true, active = false); Spacer(Modifier.width(10.dp)); Text("Collegato: $linkedEmail", style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis) }
        Spacer(Modifier.height(12.dp))
        Button(onClick = onSearch, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("Cerca i dispositivi") }
    }
    PccCard {
        Text(if (linkedEmail != null) "Cambia account" else "Account TP-Link", style = MaterialTheme.typography.titleMedium)
        Spacer(Modifier.height(6.dp))
        Hint("Le stesse email e password dell'app Tapo. Servono al PC per trovare e comandare prese e lampadine.")
        Spacer(Modifier.height(8.dp))
        OutlinedTextField(email, onEmail, label = { Text("Email") }, singleLine = true, modifier = Modifier.fillMaxWidth(),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email))
        OutlinedTextField(password, onPassword, label = { Text("Password") }, singleLine = true, visualTransformation = PasswordVisualTransformation(),
            modifier = Modifier.fillMaxWidth(), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password))
        Spacer(Modifier.height(10.dp))
        Button(onClick = onSave, enabled = email.contains('@') && password.isNotEmpty(), modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("Collega e cerca") }
    }
}

@Composable
internal fun BusyCard(text: String) {
    PccCard {
        Row(verticalAlignment = Alignment.CenterVertically) {
            CircularProgressIndicator(Modifier.size(22.dp), strokeWidth = 2.dp)
            Spacer(Modifier.width(12.dp))
            Text(text, style = MaterialTheme.typography.bodyMedium)
        }
    }
}

/** LAN search results with checkboxes; devices that need an account say which and link to it. */
@Composable
internal fun FoundStep(
    candidates: List<SmartSetup.Candidate>?, selected: Set<String>, busy: String?, onBack: () -> Unit,
    onToggle: (String) -> Unit, onAdd: () -> Unit, onSearchAgain: () -> Unit, onLink: (SmartSetup.Missing) -> Unit,
) {
    val list = candidates
    val addable = list.orEmpty().filter { it.addable }
    SetupHeader(
        when {
            list == null -> "Cerco in rete…"
            addable.isEmpty() -> "Nessun dispositivo nuovo"
            addable.size == 1 -> "Ho trovato 1 dispositivo"
            else -> "Ho trovato ${addable.size} dispositivi"
        }, onBack, step = if (list == null) null else "Ricerca finita",
    )
    if (list == null || busy != null) { BusyCard(busy ?: "Cerco sulla stessa rete del PC (circa 7 secondi)…"); return }
    if (addable.isNotEmpty()) Hint("Scegli quali aggiungere. I nomi si cambiano anche dopo.")
    val ready = list.filter { it.missing == null }
    if (ready.isNotEmpty()) PccCard {
        ready.forEachIndexed { i, c ->
            Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).then(if (c.addable) Modifier.clickable { onToggle(c.key) } else Modifier), verticalAlignment = Alignment.CenterVertically) {
                if (c.addable) Checkbox(checked = c.key in selected, onCheckedChange = { onToggle(c.key) })
                else Box(Modifier.size(48.dp), contentAlignment = Alignment.Center) { Icon(Icons.Rounded.Check, null, tint = Tokens.ok) }
                Column(Modifier.weight(1f)) {
                    Text(c.name, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(listOfNotNull(SmartHome.providerLabel(c.found.provider), c.found.model).joinToString(" · "), style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                StatusPill(if (c.addable) "Nuovo" else "Già aggiunto", if (c.addable) MaterialTheme.colorScheme.primary else Tokens.ok)
            }
            if (i < ready.lastIndex) Box(Modifier.fillMaxWidth().height(1.dp).background(MaterialTheme.colorScheme.outlineVariant))
        }
    }
    list.filter { it.missing != null }.groupBy { it.missing!! }.forEach { (missing, items) ->
        WarnCard("${items.size} ${if (items.size == 1) "ha" else "hanno"} bisogno di un passo in più", items.joinToString { it.name }, SmartSetup.missingText(missing)) {
            when (missing) {
                SmartSetup.Missing.SMART_LIFE -> TextButton(onClick = { onLink(missing) }) { Text("Collega Smart Life") }
                SmartSetup.Missing.TAPO -> TextButton(onClick = { onLink(missing) }) { Text("Collega Tapo") }
                SmartSetup.Missing.BROADLINK_UNLOCK -> {}
            }
        }
    }
    if (list.isEmpty()) WarnCard("Non ho trovato niente", null,
        "Controlla che i dispositivi siano accesi e che il PC sia sulla stessa Wi-Fi (non la rete ospiti). Se il PC è collegato via cavo va bene, purché sia lo stesso router. Il firewall di Windows deve lasciar passare l'agent.") {}
    Spacer(Modifier.height(4.dp))
    if (addable.isNotEmpty()) Button(onClick = onAdd, enabled = selected.isNotEmpty(), modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) {
        Text(when (val n = selected.size) { 0 -> "Seleziona almeno un dispositivo"; 1 -> "Aggiungi 1 dispositivo"; else -> "Aggiungi i $n selezionati" })
    }
    TextButton(onClick = onSearchAgain, modifier = Modifier.fillMaxWidth()) { Text("Cerca di nuovo") }
}

@Composable
private fun WarnCard(title: String, names: String?, body: String, actions: @Composable () -> Unit) {
    PccCard(Modifier.border(1.dp, Tokens.warn.copy(alpha = 0.35f), RoundedCornerShape(Tokens.radiusL))) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Rounded.WarningAmber, null, tint = Tokens.warn, modifier = Modifier.size(18.dp))
            Spacer(Modifier.width(8.dp))
            Text(title, style = MaterialTheme.typography.titleSmall, color = Tokens.warn)
        }
        names?.let { Spacer(Modifier.height(4.dp)); Text(it, style = MaterialTheme.typography.bodyMedium) }
        Spacer(Modifier.height(4.dp))
        Hint(body)
        actions()
    }
}

/** Result of linking an account (or Aggiorna): what was added, what the PC couldn't reach and why. */
@Composable
internal fun SyncResultStep(result: SmartSyncResult, onBack: () -> Unit, onDone: () -> Unit, onSearchAgain: () -> Unit) {
    SetupHeader(SmartSetup.resultTitle(result), onBack, step = "Fatto")
    if (result.added.isNotEmpty()) PccCard {
        result.added.forEach { name ->
            Row(Modifier.heightIn(min = 40.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Rounded.Check, null, tint = Tokens.ok, modifier = Modifier.size(18.dp)); Spacer(Modifier.width(10.dp))
                Text(name, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
    }
    if (result.updated.isNotEmpty()) Hint("Aggiornati (indirizzo o chiave nuovi): ${result.updated.joinToString()}")
    if (result.notOnLan.isNotEmpty()) WarnCard("${result.notOnLan.size} dell'account non ${if (result.notOnLan.size == 1) "risponde" else "rispondono"}", result.notOnLan.joinToString(),
        "Forse sono spenti o su un'altra Wi-Fi (es. rete ospiti). Li riprovo da solo quando tocchi Aggiorna.") {}
    result.needs.forEach { WarnCard("Serve un passo in più", null, SmartSetup.explain(it)) {} }
    result.errors.forEach { WarnCard("Qualcosa non ha funzionato", null, SmartSetup.explain(it)) {} }
    Spacer(Modifier.height(4.dp))
    Button(onClick = onDone, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("Fatto") }
    TextButton(onClick = onSearchAgain, modifier = Modifier.fillMaxWidth()) { Text("Collega un'altra app") }
}

/** Advanced: manual add by IP, Tuya IoT project, unlink accounts. The Tuya card is passed in (it keeps its own fields). */
@Composable
internal fun AdvancedOptions(accounts: SmartAccounts?, onManualAdd: () -> Unit, onUnlink: (String) -> Unit, tuyaCard: @Composable () -> Unit) {
    PccCard {
        Text("Aggiungi a mano", style = MaterialTheme.typography.titleMedium)
        Hint("Solo se la ricerca non lo trova: serve l'indirizzo IP (riservalo nel router, così non cambia).")
        Spacer(Modifier.height(8.dp))
        OutlinedButton(onClick = onManualAdd) { Icon(Icons.Rounded.Add, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Aggiungi con IP") }
    }
    if (accounts?.smartLife?.configured == true || accounts?.tapo?.configured == true) PccCard {
        Text("Scollega account", style = MaterialTheme.typography.titleMedium)
        Hint("I dispositivi restano, ma non vengono più aggiornati da quell'account.")
        if (accounts.smartLife.configured) Row(verticalAlignment = Alignment.CenterVertically) {
            Text("Smart Life" + (accounts.smartLife.username?.let { ": $it" } ?: ""), Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
            TextButton(onClick = { onUnlink("smartlife") }) { Text("Scollega") }
        }
        if (accounts.tapo.configured) Row(verticalAlignment = Alignment.CenterVertically) {
            Text("Tapo" + (accounts.tapo.email?.let { ": $it" } ?: ""), Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
            TextButton(onClick = { onUnlink("tapo") }) { Text("Scollega") }
        }
    }
    tuyaCard()
}

/** Kind chips for the manual dialog. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun KindChips(kind: String, onKind: (String) -> Unit) {
    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        listOf(SmartHome.LIGHT, SmartHome.PLUG).forEach { k -> FilterChip(selected = kind == k, onClick = { onKind(k) }, label = { Text(SmartHome.kindLabel(k)) }) }
    }
}
