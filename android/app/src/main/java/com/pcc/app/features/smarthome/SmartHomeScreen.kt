package com.pcc.app.features.smarthome

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.Delete
import androidx.compose.material.icons.rounded.Edit
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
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
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.components.SectionTitle
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.model.Actions
import com.pcc.core.smarthome.DiscoveredSmartDevice
import com.pcc.core.smarthome.SmartAccounts
import com.pcc.core.smarthome.SmartDevice
import com.pcc.core.smarthome.SmartDeviceInput
import com.pcc.core.smarthome.SmartLifeQr
import com.pcc.core.smarthome.SmartHome
import com.pcc.core.smarthome.SmartSyncResult
import kotlinx.coroutines.launch

/**
 * Smart-home management: TP-Link and Tuya accounts (stored encrypted on the PC, never on the phone), LAN search,
 * adding/editing devices, and learning remote buttons. Everyday control is in the Home widgets.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SmartHomeScreen(onBack: () -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var devices by remember { mutableStateOf<List<SmartDevice>?>(null) }
    var accounts by remember { mutableStateOf<SmartAccounts?>(null) }
    var found by remember { mutableStateOf<List<DiscoveredSmartDevice>?>(null) }
    var searching by remember { mutableStateOf(false) }
    var editing by remember { mutableStateOf<SmartDeviceInput?>(null) }
    var removing by remember { mutableStateOf<SmartDevice?>(null) }
    var learning by remember { mutableStateOf<SmartDevice?>(null) }
    var error by remember { mutableStateOf<String?>(null) }

    fun agentCall(block: suspend (com.pcc.core.agent.AgentClient) -> Unit) = scope.launch {
        val agent = c.agent() ?: run { error = "Nessun PC collegato"; return@launch }
        try { block(agent); error = null }
        catch (e: Exception) { snackbar.showSnackbar(e.message ?: "Operazione non riuscita") }
    }
    var syncing by remember { mutableStateOf(false) }
    var lastSync by remember { mutableStateOf<SmartSyncResult?>(null) }
    fun sync() {
        if (syncing) return
        syncing = true
        agentCall { a ->
            try {
                snackbar.showSnackbar("Leggo gli account e cerco in rete…")
                val r = a.syncSmartHome()
                lastSync = r
                devices = SmartHome.sorted(a.smartDevices(withState = true))
                snackbar.showSnackbar(r.summary())
            } finally { syncing = false }
        }
    }
    fun reload() = agentCall { a ->
        devices = SmartHome.sorted(a.smartDevices(withState = true))
        accounts = a.smartAccounts()
    }
    LaunchedEffect(Unit) { reload() }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(Tokens.pad), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Indietro") }
            Text("Casa smart", style = MaterialTheme.typography.titleLarge)
        }
        Text("Il PC comanda i dispositivi in rete locale. Password e chiavi restano sul PC, cifrate (DPAPI): il telefono non le conserva.",
            style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
        error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodySmall) }

        // ---- devices
        PccCard {
            SectionTitle("Dispositivi") {
                IconButton(onClick = { editing = SmartDeviceInput(provider = "magichome", kind = SmartHome.LIGHT) }) { Icon(Icons.Rounded.Add, "Aggiungi a mano") }
            }
            val list = devices
            when {
                list == null -> CircularProgressIndicator(Modifier.size(24.dp))
                list.isEmpty() -> Text("Nessun dispositivo. Collega i tuoi account e tocca \"Sincronizza\", oppure usa \"Cerca in rete\" o +.", style = MaterialTheme.typography.bodySmall, color = Tokens.muted)
                else -> list.forEach { d ->
                    DeviceRow(d, onEdit = { editing = d.toInput() }, onRemove = { removing = d }, onLearn = { learning = d },
                        onDeleteButton = { b -> scope.launch {
                            val r = c.engine.execute(Actions.of("smarthome.remote_delete", "Elimina tasto", "device" to d.id, "button" to b))
                            snackbar.showSnackbar(r.message); reload()
                        } })
                }
            }
        }

        // ---- LAN search
        PccCard {
            SectionTitle("Cerca in rete") {
                if (searching) CircularProgressIndicator(Modifier.size(20.dp))
                else IconButton(onClick = { searching = true; agentCall { a -> try { found = a.discoverSmartDevices() } finally { searching = false } } }) { Icon(Icons.Rounded.Search, "Cerca") }
            }
            Text("Trova Magic Home, Tapo, Broadlink e Smart Life/Tuya sulla stessa rete del PC (circa 7 secondi).", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
            found?.let { list ->
                if (list.isEmpty()) Text("Nessun dispositivo trovato. Il PC è sulla stessa rete Wi-Fi/LAN? Il firewall di Windows può bloccare le risposte UDP.",
                    style = MaterialTheme.typography.bodySmall, color = Tokens.warn)
                list.forEach { f ->
                    Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text("${f.name ?: SmartHome.providerLabel(f.provider)}", style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            Text(listOfNotNull(SmartHome.providerLabel(f.provider), f.host, f.model, f.tuyaVersion?.let { "v$it" }).joinToString(" · "),
                                style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                            f.note?.let { Text(it, style = MaterialTheme.typography.labelSmall, color = Tokens.warn) }
                        }
                        if (f.addedAs != null) Text("Aggiunto", style = MaterialTheme.typography.labelSmall, color = Tokens.ok)
                        else TextButton(onClick = { editing = f.toInput() }) { Text("Aggiungi") }
                    }
                }
            }
        }

        // ---- accounts
        accounts?.let { acc ->
            PccCard {
                SectionTitle("I tuoi account") {
                    if (syncing) CircularProgressIndicator(Modifier.size(20.dp))
                }
                Text("Collega Smart Life e TP-Link: il PC legge l'elenco dei dispositivi (nomi e chiavi), li trova in rete e li aggiunge. " +
                    "Magic Home e Broadlink non hanno bisogno dell'account: vengono aggiunti dalla rete.",
                    style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                Button(enabled = !syncing, onClick = { sync() }) { Text("Sincronizza tutti i dispositivi") }
                lastSync?.let { r ->
                    Text(r.summary(), style = MaterialTheme.typography.bodySmall, color = if (r.errors.isEmpty()) Tokens.muted else Tokens.warn)
                    r.needs.forEach { Text(it, style = MaterialTheme.typography.labelSmall, color = Tokens.warn) }
                }
            }
            SmartLifeCard(acc, onLinked = { linked -> accounts = linked; snackbar.showSnackbar("Smart Life collegato"); sync() },
                onClear = { agentCall { a -> accounts = a.clearSmartAccount("smartlife") } })
            TapoAccountCard(acc, onSave = { email, pw -> agentCall { a -> accounts = a.setTapoAccount(email, pw); snackbar.showSnackbar("Account TP-Link salvato sul PC"); sync() } },
                onClear = { agentCall { a -> accounts = a.clearSmartAccount("tapo") } })
            TuyaCloudCard(acc, onSave = { id, secret, region -> agentCall { a -> accounts = a.setTuyaCloud(id, secret, region); snackbar.showSnackbar("Progetto Tuya salvato sul PC"); sync() } },
                onClear = { agentCall { a -> accounts = a.clearSmartAccount("tuya") } })
        }
        Spacer(Modifier.height(32.dp))
    }

    editing?.let { input ->
        DeviceDialog(input, onDismiss = { editing = null }, onSave = { saved ->
            agentCall { a -> a.saveSmartDevice(saved); editing = null; devices = SmartHome.sorted(a.smartDevices(withState = true)); found = found?.map { if (it.host == saved.host && it.provider == saved.provider) it.copy(addedAs = saved.name) else it } }
        })
    }
    removing?.let { d ->
        AlertDialog(onDismissRequest = { removing = null }, title = { Text("Rimuovere ${d.name}?") },
            text = { Text(if (d.kind == SmartHome.REMOTE) "Anche i tasti imparati vengono eliminati." else "Il dispositivo resta configurato nella sua app; qui non sarà più comandabile.") },
            confirmButton = { TextButton(onClick = { removing = null; agentCall { a -> a.removeSmartDevice(d.id); reload() } }) { Text("Rimuovi") } },
            dismissButton = { TextButton(onClick = { removing = null }) { Text("Annulla") } })
    }
    learning?.let { d ->
        LearnDialog(d, onDismiss = { learning = null; reload() })
    }
}

private fun SmartDevice.toInput() = SmartDeviceInput(id = id, name = name, provider = provider, kind = kind, host = host, room = room, mac = mac,
    model = model, tuyaId = tuyaId, tuyaVersion = tuyaVersion, devType = devType, protocol = protocol)

private fun DiscoveredSmartDevice.toInput() = SmartDeviceInput(name = name, provider = provider, kind = kind, host = host, mac = mac, model = model,
    tuyaId = tuyaId, tuyaVersion = tuyaVersion?.takeIf { it in listOf("3.3", "3.4", "3.5") } ?: if (provider == "tuya") "3.3" else null, devType = devType)

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun DeviceRow(d: SmartDevice, onEdit: () -> Unit, onRemove: () -> Unit, onLearn: () -> Unit, onDeleteButton: (String) -> Unit) {
    Column(Modifier.fillMaxWidth().padding(vertical = 6.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(d.name, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(listOfNotNull(SmartHome.providerLabel(d.provider), SmartHome.kindLabel(d.kind), d.room, d.host).joinToString(" · "),
                    style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                val s = d.state
                when {
                    s == null -> {}
                    !s.online -> Text(s.error ?: "Non raggiungibile", style = MaterialTheme.typography.labelSmall, color = Tokens.warn)
                    else -> Text("In linea" + (s.on?.let { if (it) " · acceso" else " · spento" } ?: ""), style = MaterialTheme.typography.labelSmall, color = Tokens.ok)
                }
                if (d.provider == "tuya" && !d.hasLocalKey) Text("Manca la local key", style = MaterialTheme.typography.labelSmall, color = Tokens.warn)
            }
            IconButton(onClick = onEdit) { Icon(Icons.Rounded.Edit, "Modifica ${d.name}") }
            IconButton(onClick = onRemove) { Icon(Icons.Rounded.Delete, "Rimuovi ${d.name}") }
        }
        if (d.kind == SmartHome.REMOTE) {
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                d.buttons.forEach { b ->
                    FilterChip(selected = false, onClick = {}, label = { Text(b.name + if (b.signal == "rf") " (RF)" else "") })
                }
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(onClick = onLearn) { Text("Impara un tasto") }
                if (d.buttons.isNotEmpty()) {
                    var deleting by remember { mutableStateOf(false) }
                    TextButton(onClick = { deleting = true }) { Text("Elimina tasti…") }
                    if (deleting) AlertDialog(onDismissRequest = { deleting = false }, title = { Text("Elimina un tasto") },
                        text = { Column { d.buttons.forEach { b -> TextButton(onClick = { deleting = false; onDeleteButton(b.name) }) { Text(b.name) } } } },
                        confirmButton = { TextButton(onClick = { deleting = false }) { Text("Chiudi") } })
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun DeviceDialog(initial: SmartDeviceInput, onDismiss: () -> Unit, onSave: (SmartDeviceInput) -> Unit) {
    var provider by remember { mutableStateOf(initial.provider ?: "magichome") }
    var name by remember { mutableStateOf(initial.name ?: "") }
    var host by remember { mutableStateOf(initial.host ?: "") }
    var kind by remember { mutableStateOf(initial.kind ?: SmartHome.LIGHT) }
    var room by remember { mutableStateOf(initial.room ?: "") }
    var tuyaId by remember { mutableStateOf(initial.tuyaId ?: "") }
    var tuyaVersion by remember { mutableStateOf(initial.tuyaVersion ?: "3.3") }
    var localKey by remember { mutableStateOf("") }
    var mac by remember { mutableStateOf(initial.mac ?: "") }
    val isNew = initial.id == null
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(if (isNew) "Aggiungi dispositivo" else "Modifica ${initial.name}") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (isNew) FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    SmartHome.providers.forEach { p ->
                        FilterChip(selected = provider == p, onClick = { provider = p; if (p == "broadlink") kind = SmartHome.REMOTE else if (kind == SmartHome.REMOTE) kind = SmartHome.LIGHT },
                            label = { Text(SmartHome.providerLabel(p)) })
                    }
                }
                OutlinedTextField(name, { name = it }, label = { Text("Nome (es. Luce scrivania)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                OutlinedTextField(host, { host = it.trim() }, label = { Text("Indirizzo IP") }, singleLine = true, modifier = Modifier.fillMaxWidth(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                    supportingText = { Text("Riserva l'IP nel router, così non cambia.") })
                OutlinedTextField(room, { room = it }, label = { Text("Stanza (facoltativa)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                if (provider != "broadlink") FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    listOf(SmartHome.LIGHT, SmartHome.PLUG).forEach { k -> FilterChip(selected = kind == k, onClick = { kind = k }, label = { Text(SmartHome.kindLabel(k)) }) }
                }
                if (provider == "broadlink") OutlinedTextField(mac, { mac = it.trim() }, label = { Text("MAC (dalla ricerca in rete)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                if (provider == "tapo") Text("Serve l'account TP-Link (sezione Account più sotto).", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                if (provider == "tuya") {
                    OutlinedTextField(tuyaId, { tuyaId = it.trim() }, label = { Text("ID dispositivo Tuya") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    OutlinedTextField(localKey, { localKey = it.trim() }, label = { Text(if (isNew) "Local key (16 caratteri)" else "Nuova local key (vuoto = invariata)") },
                        singleLine = true, visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth(),
                        supportingText = { Text("Più semplice: importa dal cloud Tuya (sezione Account).") })
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        listOf("3.3", "3.4", "3.5").forEach { v -> FilterChip(selected = tuyaVersion == v, onClick = { tuyaVersion = v }, label = { Text("v$v") }) }
                    }
                }
            }
        },
        confirmButton = {
            Button(enabled = name.isNotBlank() && host.isNotBlank(), onClick = {
                onSave(initial.copy(name = name.trim(), provider = provider, host = host, kind = if (provider == "broadlink") SmartHome.REMOTE else kind,
                    room = room.trim(), mac = mac.ifBlank { null }, tuyaId = tuyaId.ifBlank { null }.takeIf { provider == "tuya" },
                    tuyaVersion = tuyaVersion.takeIf { provider == "tuya" }, localKey = localKey.ifBlank { null }))
            }) { Text("Salva") }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Annulla") } },
    )
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun LearnDialog(d: SmartDevice, onDismiss: () -> Unit) {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    var name by remember { mutableStateOf("") }
    var signal by remember { mutableStateOf("ir") }
    var running by remember { mutableStateOf(false) }
    var result by remember { mutableStateOf<String?>(null) }
    AlertDialog(
        onDismissRequest = { if (!running) onDismiss() },
        title = { Text("Impara un tasto · ${d.name}") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(name, { name = it }, label = { Text("Nome del tasto (es. TV accesa)") }, singleLine = true, enabled = !running, modifier = Modifier.fillMaxWidth())
                FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    FilterChip(selected = signal == "ir", onClick = { signal = "ir" }, label = { Text("Infrarossi") }, enabled = !running)
                    FilterChip(selected = signal == "rf", onClick = { signal = "rf" }, label = { Text("Radio (RF, modelli Pro)") }, enabled = !running)
                }
                Text(
                    when {
                        running && signal == "ir" -> "Ora punta il telecomando originale verso il Broadlink e premi il tasto (entro 30 secondi)."
                        running -> "Tieni premuto il tasto vicino al Broadlink finché la frequenza viene trovata, poi premilo di nuovo brevemente."
                        else -> result ?: "Tocca Impara, poi premi il tasto sul telecomando originale."
                    },
                    style = MaterialTheme.typography.bodySmall, color = if (result != null && !running) Tokens.ok else MaterialTheme.colorScheme.onSurfaceVariant,
                )
                if (running) CircularProgressIndicator(Modifier.size(24.dp))
            }
        },
        confirmButton = {
            Button(enabled = !running && name.isNotBlank(), onClick = {
                running = true; result = null
                scope.launch {
                    val r = c.engine.execute(Actions.of("smarthome.remote_learn", "Impara ${name.trim()}", "device" to d.id, "button" to name.trim(), "signal" to signal))
                    result = r.message
                    running = false
                    if (r.isSuccess) name = ""
                }
            }) { Text("Impara") }
        },
        dismissButton = { TextButton(enabled = !running, onClick = onDismiss) { Text("Chiudi") } },
    )
}

@Composable
private fun TapoAccountCard(acc: SmartAccounts, onSave: (String, String) -> Unit, onClear: () -> Unit) {
    var email by remember { mutableStateOf("") }
    var password by remember { mutableStateOf("") }
    PccCard {
        SectionTitle("Account TP-Link (Tapo)")
        Text(if (acc.tapo.configured) "Collegato: ${acc.tapo.email}" else "Non collegato. Usa l'email e la password dell'app Tapo: servono per l'elenco e per comandarli.",
            style = MaterialTheme.typography.labelSmall, color = if (acc.tapo.configured) Tokens.ok else Tokens.muted)
        OutlinedTextField(email, { email = it.trim() }, label = { Text("Email TP-Link") }, singleLine = true, modifier = Modifier.fillMaxWidth(),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Email))
        OutlinedTextField(password, { password = it }, label = { Text("Password") }, singleLine = true, visualTransformation = PasswordVisualTransformation(),
            modifier = Modifier.fillMaxWidth(), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(enabled = email.contains('@') && password.isNotEmpty(), onClick = { onSave(email, password); password = "" }) { Text("Salva sul PC") }
            if (acc.tapo.configured) TextButton(onClick = onClear) { Text("Rimuovi") }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun TuyaCloudCard(acc: SmartAccounts, onSave: (String, String, String) -> Unit, onClear: () -> Unit) {
    var id by remember { mutableStateOf("") }
    var secret by remember { mutableStateOf("") }
    var region by remember { mutableStateOf(acc.tuyaCloud.region ?: "eu") }
    PccCard {
        SectionTitle("Alternativa: progetto Tuya IoT")
        Text(
            "Solo se il collegamento Smart Life qui sopra non funziona: crea un progetto Cloud su iot.tuya.com (Data Center: Central Europe), " +
                "collega l'app Smart Life con il QR (Devices → Link App Account) e copia qui Access ID e Access Secret.",
            style = MaterialTheme.typography.labelSmall, color = Tokens.muted,
        )
        Text(if (acc.tuyaCloud.configured) "Progetto impostato (regione ${acc.tuyaCloud.region})." else "Progetto non impostato.",
            style = MaterialTheme.typography.labelSmall, color = if (acc.tuyaCloud.configured) Tokens.ok else Tokens.muted)
        OutlinedTextField(id, { id = it.trim() }, label = { Text("Access ID / Client ID") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        OutlinedTextField(secret, { secret = it.trim() }, label = { Text("Access Secret") }, singleLine = true, visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            acc.tuyaCloud.regions.ifEmpty { listOf("eu", "us", "cn", "in") }.forEach { r -> FilterChip(selected = region == r, onClick = { region = r }, label = { Text(r) }) }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(enabled = id.isNotBlank() && secret.isNotBlank(), onClick = { onSave(id, secret, region); secret = "" }) { Text("Salva sul PC") }
            if (acc.tuyaCloud.configured) TextButton(onClick = onClear) { Text("Rimuovi") }
        }
        Spacer(Modifier.width(1.dp))
    }
}

/**
 * Smart Life / Tuya Smart: the user copies the User Code from the app, the PC asks for a QR code, and the Smart Life
 * app scans it (shown on the PC screen too, since a phone cannot scan its own screen) and approves.
 */
@Composable
private fun SmartLifeCard(acc: SmartAccounts, onLinked: suspend (SmartAccounts) -> Unit, onClear: () -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var userCode by remember { mutableStateOf("") }
    var qr by remember { mutableStateOf<SmartLifeQr?>(null) }
    var waiting by remember { mutableStateOf(false) }
    PccCard {
        SectionTitle("Smart Life / Tuya Smart") { if (waiting) CircularProgressIndicator(Modifier.size(20.dp)) }
        if (acc.smartLife.configured) {
            Text("Collegato${acc.smartLife.username?.let { ": $it" } ?: ""}", style = MaterialTheme.typography.labelSmall, color = Tokens.ok)
            TextButton(onClick = onClear) { Text("Scollega") }
        } else {
        Text("1. Nell'app Smart Life: Io → Impostazioni (ingranaggio) → Account e sicurezza → User Code, e copialo qui.\n" +
            "2. Tocca \"Mostra QR\": compare sullo schermo del PC. Inquadralo con l'app Smart Life (icona di scansione in alto a destra) e conferma.",
            style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
        OutlinedTextField(userCode, { userCode = it.trim() }, label = { Text("User Code") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        Button(enabled = userCode.length >= 4 && !waiting, onClick = {
            scope.launch {
                val agent = c.agent() ?: return@launch
                try {
                    val q = agent.startSmartLifeLogin(userCode)
                    qr = q
                    waiting = true
                    if (!q.shownOnPc) snackbar.showSnackbar("Inquadra il QR qui sotto da un altro telefono o tablet con l'app Smart Life")
                    repeat(150) { // about 5 minutes
                        kotlinx.coroutines.delay(2_000)
                        val p = agent.pollSmartLifeLogin()
                        if (p.done) { qr = null; waiting = false; onLinked(p.accounts ?: agent.smartAccounts()); return@launch }
                    }
                    snackbar.showSnackbar("QR scaduto: generane uno nuovo")
                } catch (e: Exception) {
                    snackbar.showSnackbar(e.message ?: "Collegamento non riuscito")
                } finally { waiting = false }
            }
        }) { Text(if (waiting) "In attesa della conferma…" else "Mostra QR") }
        qr?.let { q ->
            Text(if (q.shownOnPc) "QR aperto sullo schermo del PC. Eccolo anche qui, se vuoi inquadrarlo da un altro dispositivo:" else "Inquadra questo QR con l'app Smart Life:",
                style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
            qrImage(q.png)?.let { img ->
                Image(img, "QR Smart Life", Modifier.size(200.dp).background(androidx.compose.ui.graphics.Color.White).padding(8.dp))
            }
        }
        }
    }
}
