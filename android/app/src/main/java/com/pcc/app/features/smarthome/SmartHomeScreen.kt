package com.pcc.app.features.smarthome

import androidx.compose.ui.graphics.ImageBitmap

import androidx.activity.compose.BackHandler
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
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.components.SectionTitle
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.agent.AgentClient
import com.pcc.core.model.Actions
import com.pcc.core.smarthome.SmartAccounts
import com.pcc.core.smarthome.SmartDevice
import com.pcc.core.smarthome.SmartDeviceInput
import com.pcc.core.smarthome.SmartHome
import com.pcc.core.smarthome.SmartSetup
import com.pcc.core.smarthome.SmartSyncResult
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** Pages of the screen: the list, then the guided steps of "Aggiungi dispositivi". */
private enum class Page { HOME, CHOOSE, SMART_LIFE, PHONE_SMART_LIFE, TAPO, FOUND, RESULT }

/**
 * Settings → Casa smart. One "Aggiungi dispositivi" button leads through: which app → link it (Smart Life QR, Tapo
 * login) or search the LAN (Broadlink, Magic Home, Surplife) → what was found/added. Accounts are stored encrypted on
 * the PC, never on the phone. Manual add by IP and the Tuya IoT project are under "Opzioni avanzate".
 */
@Composable
fun SmartHomeScreen(onBack: () -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val clipboard = LocalClipboardManager.current
    val context = androidx.compose.ui.platform.LocalContext.current
    val scope = rememberCoroutineScope()
    var page by remember { mutableStateOf(Page.HOME) }
    var pcDevices by remember { mutableStateOf<List<SmartDevice>?>(null) }
    // Devices read by this phone's own Smart Life login (work with the PC off); their state wins over the PC's LAN one.
    var cloudDevices by remember { mutableStateOf<List<SmartDevice>?>(null) }
    val devices = SmartHome.merge(pcDevices, cloudDevices)
    val phoneLinked by c.smartLife.linked.collectAsState()
    var phoneUi by remember { mutableStateOf(SmartLifeUi()) }
    var accounts by remember { mutableStateOf<SmartAccounts?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    var refreshing by remember { mutableStateOf(false) }
    var advancedOpen by remember { mutableStateOf(false) }
    var editing by remember { mutableStateOf<SmartDeviceInput?>(null) }
    var removing by remember { mutableStateOf<SmartDevice?>(null) }
    var learning by remember { mutableStateOf<SmartDevice?>(null) }
    // wizard state
    var source by remember { mutableStateOf(SmartSetup.Source.ALL) }
    var candidates by remember { mutableStateOf<List<SmartSetup.Candidate>?>(null) }
    var selected by remember { mutableStateOf(emptySet<String>()) }
    var busy by remember { mutableStateOf<String?>(null) }
    var result by remember { mutableStateOf<SmartSyncResult?>(null) }
    var smartLife by remember { mutableStateOf(SmartLifeUi()) }
    var smartLifeJob by remember { mutableStateOf<Job?>(null) }
    var tapoEmail by remember { mutableStateOf("") }
    var tapoPassword by remember { mutableStateOf("") }

    fun agentCall(block: suspend (AgentClient) -> Unit) = scope.launch {
        val agent = c.agent() ?: run {
            if (c.smartLife.linked.value) snackbar.showSnackbar("PC non collegato: le luci Smart Life funzionano lo stesso da questo telefono; per le altre marche serve il PC.")
            else error = "Nessun PC collegato"
            return@launch
        }
        try { block(agent); error = null }
        catch (e: Exception) { snackbar.showSnackbar(SmartSetup.explain(e.message ?: "Operazione non riuscita")) }
    }
    suspend fun loadDevices(a: AgentClient) { pcDevices = a.smartDevices(withState = true) }
    fun loadCloud() {
        if (!c.smartLife.linked.value) { cloudDevices = null; return }
        scope.launch {
            try { cloudDevices = c.smartLife.cloud.devices() }
            catch (e: kotlinx.coroutines.CancellationException) { throw e }
            catch (e: Exception) { snackbar.showSnackbar(SmartSetup.explain(e.message ?: "Smart Life non risponde")) }
        }
    }
    fun reload() {
        loadCloud()
        scope.launch {
            val agent = c.agent() ?: run { if (!c.smartLife.linked.value) error = "Nessun PC collegato"; return@launch }
            try { loadDevices(agent); accounts = agent.smartAccounts(); error = null }
            catch (e: Exception) { if (cloudDevices == null) snackbar.showSnackbar(SmartSetup.explain(e.message ?: "Operazione non riuscita")) }
        }
    }
    LaunchedEffect(Unit) { reload() }

    fun goHome() {
        smartLifeJob?.cancel()
        if (phoneUi.waiting) scope.launch { runCatching { c.agent()?.hidePhoneSmartLifeQr() } }
        smartLife = smartLife.copy(waiting = false, qr = null, secondsLeft = null, busy = null)
        phoneUi = phoneUi.copy(waiting = false, qr = null, secondsLeft = null, busy = null)
        busy = null; page = Page.HOME
    }

    /** Reads every linked account and the LAN, adds what is new, then shows the result page. */
    fun syncAndShow(label: String) {
        busy = label
        agentCall { a ->
            try {
                val r = a.syncSmartHome()
                result = r
                loadDevices(a)
                accounts = a.smartAccounts()
                page = Page.RESULT
            } finally { busy = null; smartLife = smartLife.copy(busy = null) }
        }
    }

    fun search() {
        candidates = null; selected = emptySet(); page = Page.FOUND
        agentCall { a ->
            val found = SmartSetup.filter(a.discoverSmartDevices(), source)
            val list = SmartSetup.candidates(found, devices.orEmpty().map { it.name })
            candidates = list
            selected = list.filter { it.addable }.map { it.key }.toSet()
        }.invokeOnCompletion { if (candidates == null) candidates = emptyList() }
    }

    fun pick(s: SmartSetup.Source) {
        source = s
        when (s) {
            // Without the PC the phone links Smart Life by itself.
            SmartSetup.Source.SMART_LIFE -> page = if (c.events.state.value == com.pcc.app.net.ConnectionState.CONNECTED) Page.SMART_LIFE else Page.PHONE_SMART_LIFE
            SmartSetup.Source.TAPO -> { tapoEmail = accounts?.tapo?.email.orEmpty(); page = Page.TAPO }
            else -> search()
        }
    }

    fun addSelected() {
        val chosen = candidates.orEmpty().filter { it.key in selected && it.addable }
        busy = if (chosen.size == 1) "Aggiungo ${chosen[0].name}…" else "Aggiungo ${chosen.size} dispositivi…"
        agentCall { a ->
            val added = mutableListOf<String>(); val errors = mutableListOf<String>()
            try {
                chosen.forEach { cand ->
                    try { added += a.saveSmartDevice(SmartSetup.input(cand)).name }
                    catch (e: Exception) { errors += "${cand.name}: ${e.message ?: "non aggiunto"}" }
                }
                loadDevices(a)
                result = SmartSyncResult(added = added, errors = errors, devices = devices?.size ?: 0)
                page = Page.RESULT
            } finally { busy = null }
        }
    }

    fun showSmartLifeQr() {
        smartLifeJob?.cancel()
        smartLifeJob = scope.launch {
            val agent = c.agent() ?: run { snackbar.showSnackbar("Nessun PC collegato"); return@launch }
            try {
                val q = agent.startSmartLifeLogin(smartLife.userCode)
                smartLife = smartLife.copy(waiting = true, qr = qrImage(q.png), shownOnPc = q.shownOnPc, secondsLeft = 300)
                repeat(150) { i -> // about 5 minutes
                    delay(2_000)
                    smartLife = smartLife.copy(secondsLeft = 300 - (i + 1) * 2)
                    val p = agent.pollSmartLifeLogin()
                    if (p.done) {
                        accounts = p.accounts ?: agent.smartAccounts()
                        smartLife = smartLife.copy(waiting = false, qr = null, secondsLeft = null, busy = "Collegato. Cerco i tuoi dispositivi in rete…")
                        syncAndShow("Collegato. Cerco i tuoi dispositivi in rete…")
                        return@launch
                    }
                }
                smartLife = smartLife.copy(waiting = false, qr = null, secondsLeft = null)
                snackbar.showSnackbar("Il QR è scaduto: tocca di nuovo Mostra QR")
            } catch (e: kotlinx.coroutines.CancellationException) { throw e }
            catch (e: Exception) {
                smartLife = smartLife.copy(waiting = false, qr = null, secondsLeft = null)
                snackbar.showSnackbar(SmartSetup.explain(e.message ?: "Collegamento non riuscito"))
            }
        }
    }

    /** This phone's own login: QR on the phone (and on the PC screen when it is on), approved in the Smart Life app. */
    fun showPhoneQr() {
        smartLifeJob?.cancel()
        smartLifeJob = scope.launch {
            try {
                val text = c.smartLife.cloud.startLogin(phoneUi.userCode)
                val onPc = c.agent()?.let { a -> runCatching { a.showPhoneSmartLifeQr(text) }.getOrNull() }
                phoneUi = phoneUi.copy(waiting = true, qr = phoneQr(text), shownOnPc = onPc?.shownOnPc == true, secondsLeft = 300)
                repeat(150) { i -> // about 5 minutes
                    delay(2_000)
                    phoneUi = phoneUi.copy(secondsLeft = 300 - (i + 1) * 2)
                    val done = try { c.smartLife.cloud.pollLogin() } catch (e: kotlinx.coroutines.CancellationException) { throw e } catch (e: Exception) { false }
                    if (done) {
                        if (onPc != null) runCatching { c.agent()?.hidePhoneSmartLifeQr() }
                        phoneUi = phoneUi.copy(waiting = false, qr = null, secondsLeft = null)
                        loadCloud()
                        snackbar.showSnackbar("Smart Life collegato su questo telefono")
                        return@launch
                    }
                }
                if (onPc != null) runCatching { c.agent()?.hidePhoneSmartLifeQr() }
                phoneUi = phoneUi.copy(waiting = false, qr = null, secondsLeft = null)
                snackbar.showSnackbar("Il QR è scaduto: tocca di nuovo Mostra QR")
            } catch (e: kotlinx.coroutines.CancellationException) { throw e }
            catch (e: Exception) {
                phoneUi = phoneUi.copy(waiting = false, qr = null, secondsLeft = null)
                snackbar.showSnackbar(SmartSetup.explain(e.message ?: "Collegamento non riuscito"))
            }
        }
    }

    fun shareQrImage(qr: ImageBitmap?) {
        if (qr != null && !shareQr(context, qr)) scope.launch { snackbar.showSnackbar("Non riesco a inviare il QR") }
    }
    fun saveQrImage(qr: ImageBitmap?) {
        if (qr == null) return
        val saved = saveQr(context, qr)
        scope.launch { snackbar.showSnackbar(if (saved) "QR salvato nelle immagini. Vale 5 minuti" else "Non riesco a salvarlo: usa Invia QR") }
    }

    /** Devices read only from this phone's Smart Life login are managed in the Smart Life app, not on the PC. */
    fun phoneOnly(d: SmartDevice) = d.id.startsWith(com.pcc.core.smarthome.SmartLifeDirect.ID_PREFIX)

    BackHandler(enabled = page != Page.HOME) {
        if (page == Page.PHONE_SMART_LIFE) { goHome(); return@BackHandler }
        page = when (page) { Page.SMART_LIFE, Page.TAPO, Page.FOUND -> { smartLifeJob?.cancel(); smartLife = smartLife.copy(waiting = false, qr = null); Page.CHOOSE }; else -> { goHome(); Page.HOME } }
    }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(Tokens.pad), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
        val backToChoose = { smartLifeJob?.cancel(); smartLife = smartLife.copy(waiting = false, qr = null); page = Page.CHOOSE }
        when (page) {
            Page.HOME -> {
                SetupHeader("Casa smart", onBack)
                SmartHomeOverview(
                    devices = devices, accounts = accounts, refreshing = refreshing, error = error,
                    onAdd = { page = Page.CHOOSE },
                    onRefresh = {
                        refreshing = true
                        loadCloud()
                        if (c.agent() == null) refreshing = false
                        agentCall { a ->
                            try { val r = a.syncSmartHome(); loadDevices(a); snackbar.showSnackbar(r.summary()) } finally { refreshing = false }
                        }
                    },
                    onRetryStates = { loadCloud(); agentCall { a -> loadDevices(a) } },
                    onEdit = { if (phoneOnly(it)) scope.launch { snackbar.showSnackbar("Viene dal tuo account Smart Life: nome e stanza si cambiano nell'app Smart Life.") } else editing = it.toInput() },
                    onRemove = { if (phoneOnly(it)) scope.launch { snackbar.showSnackbar("Viene dal tuo account Smart Life: per toglierlo rimuovilo dall'app Smart Life.") } else removing = it },
                    onLearn = { learning = it },
                    onDeleteButton = { d, b -> scope.launch {
                        val r = c.engine.execute(Actions.of("smarthome.remote_delete", "Elimina tasto", "device" to d.id, "button" to b))
                        snackbar.showSnackbar(r.message); reload()
                    } },
                    advancedOpen = advancedOpen, onToggleAdvanced = { advancedOpen = !advancedOpen },
                    phoneLinked = phoneLinked,
                    onLinkPhone = { phoneUi = SmartLifeUi(userCode = smartLife.userCode); page = Page.PHONE_SMART_LIFE },
                    onUnlinkPhone = { c.smartLife.logout(); cloudDevices = null },
                ) {
                    AdvancedOptions(
                        accounts, onManualAdd = { editing = SmartDeviceInput(provider = "magichome", kind = SmartHome.LIGHT) },
                        onUnlink = { p -> agentCall { a -> accounts = a.clearSmartAccount(p) } },
                    ) {
                        accounts?.let { acc ->
                            TuyaCloudCard(acc, onSave = { id, secret, region -> agentCall { a -> accounts = a.setTuyaCloud(id, secret, region); syncAndShow("Progetto Tuya salvato. Cerco i dispositivi…"); page = Page.FOUND } },
                                onClear = { agentCall { a -> accounts = a.clearSmartAccount("tuya") } })
                        }
                    }
                }
            }
            Page.CHOOSE -> ChooseSourceStep(accounts, onBack = { goHome() }, onPick = { pick(it) })
            Page.SMART_LIFE -> SmartLifeStep(
                linked = accounts?.smartLife?.configured == true, ui = smartLife, onBack = backToChoose,
                onUserCode = { smartLife = smartLife.copy(userCode = it.trim()) },
                onPaste = { clipboard.getText()?.text?.trim()?.let { smartLife = smartLife.copy(userCode = it) } },
                onShowQr = { showSmartLifeQr() },
                onSearch = { smartLife = smartLife.copy(busy = "Cerco i tuoi dispositivi in rete…"); syncAndShow("Cerco i tuoi dispositivi in rete…") },
                onAdvanced = { goHome(); advancedOpen = true },
                onSaveQr = { saveQrImage(smartLife.qr) }, onShareQr = { shareQrImage(smartLife.qr) },
            )
            Page.PHONE_SMART_LIFE -> SmartLifeStep(
                linked = phoneLinked, ui = phoneUi, onBack = { goHome() },
                onUserCode = { phoneUi = phoneUi.copy(userCode = it.trim()) },
                onPaste = { clipboard.getText()?.text?.trim()?.let { phoneUi = phoneUi.copy(userCode = it) } },
                onShowQr = { showPhoneQr() },
                onSearch = { goHome() },
                onAdvanced = {},
                forPhone = true,
                onSaveQr = { saveQrImage(phoneUi.qr) }, onShareQr = { shareQrImage(phoneUi.qr) },
            )
            Page.TAPO -> TapoStep(
                linkedEmail = accounts?.tapo?.takeIf { it.configured }?.email, email = tapoEmail, password = tapoPassword, busy = busy,
                onBack = backToChoose, onEmail = { tapoEmail = it.trim() }, onPassword = { tapoPassword = it },
                onSave = {
                    val email = tapoEmail; val pw = tapoPassword
                    tapoPassword = ""
                    busy = "Salvo l'account sul PC e cerco i dispositivi…"
                    agentCall { a ->
                        try { accounts = a.setTapoAccount(email, pw) } catch (e: Exception) { busy = null; throw e }
                        syncAndShow("Account salvato. Cerco i dispositivi…")
                    }
                },
                onSearch = { syncAndShow("Cerco i tuoi dispositivi in rete…") },
            )
            Page.FOUND -> FoundStep(
                candidates, selected, busy, onBack = backToChoose,
                onToggle = { k -> selected = if (k in selected) selected - k else selected + k },
                onAdd = { addSelected() }, onSearchAgain = { search() },
                onLink = { m -> pick(if (m == SmartSetup.Missing.TAPO) SmartSetup.Source.TAPO else SmartSetup.Source.SMART_LIFE) },
            )
            Page.RESULT -> {
                val r = result
                if (r != null) SyncResultStep(r, onBack = { goHome() }, onDone = { goHome() }, onSearchAgain = { page = Page.CHOOSE })
                else LaunchedEffect(Unit) { page = Page.HOME }
            }
        }
        Spacer(Modifier.height(32.dp))
    }

    editing?.let { input ->
        DeviceDialog(input, onDismiss = { editing = null }, onSave = { saved ->
            agentCall { a -> a.saveSmartDevice(saved); editing = null; loadDevices(a) }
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
                if (provider == "tapo") Text("Collega prima l'account Tapo da Aggiungi dispositivi.", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
                if (provider == "tuya") {
                    OutlinedTextField(tuyaId, { tuyaId = it.trim() }, label = { Text("ID dispositivo Tuya") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    OutlinedTextField(localKey, { localKey = it.trim() }, label = { Text(if (isNew) "Local key (16 caratteri)" else "Nuova local key (vuoto = invariata)") },
                        singleLine = true, visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth(),
                        supportingText = { Text("Più semplice: collega Smart Life da Aggiungi dispositivi, la chiave arriva da sola.") })
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        listOf("3.3", "3.4", "3.5").forEach { v -> FilterChip(selected = tuyaVersion == v, onClick = { tuyaVersion = v }, label = { Text("v$v") }) }
                    }
                }
            }
        },
        confirmButton = {
            Button(enabled = name.isNotBlank() && (host.isNotBlank() || provider == "tuya"), onClick = {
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

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun TuyaCloudCard(acc: SmartAccounts, onSave: (String, String, String) -> Unit, onClear: () -> Unit) {
    var id by remember { mutableStateOf("") }
    var secret by remember { mutableStateOf("") }
    var region by remember { mutableStateOf(acc.tuyaCloud.region ?: "eu") }
    PccCard {
        SectionTitle("Alternativa: progetto Tuya IoT")
        Text(
            "Solo se il collegamento Smart Life non funziona: crea un progetto Cloud su iot.tuya.com (Data Center: Central Europe), " +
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

