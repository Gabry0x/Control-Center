package com.pcc.app.features.settings

import android.net.Uri
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.data.SecretStore
import com.pcc.app.data.ThemeMode
import com.pcc.app.features.jarvis.AuroraBrainPage
import com.pcc.app.features.jarvis.AuroraMemoryPage
import com.pcc.app.features.jarvis.AuroraSettingsState
import com.pcc.app.features.jarvis.AuroraVoicePage
import com.pcc.app.features.jarvis.ChatGptAccount
import com.pcc.app.features.jarvis.SpotifyAuroraAccount
import com.pcc.app.features.jarvis.auroraAccountStatus
import com.pcc.app.features.jarvis.rememberAuroraSettings
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.ColorPicker
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.agent.PairedPc
import com.pcc.core.agent.SecurityOptions
import com.pcc.core.ai.AiSettings
import com.pcc.core.ai.ProviderType
import com.pcc.core.security.AiMode
import com.pcc.core.smarthome.SmartAccounts
import com.pcc.core.workspace.DefaultWorkspace
import com.pcc.core.workspace.PortablePc
import com.pcc.core.workspace.PortableSettings
import com.pcc.core.workspace.WorkspaceBundle
import com.pcc.core.workspace.WorkspaceTransfer
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import java.time.Instant

private val AI_CATEGORIES = listOf("applications", "audio", "media", "hardware", "system", "web", "files", "macro", "dashboard", "plugin", "git", "smarthome")
private val AI_MODES = listOf(AiMode.DISABLED to "Niente", AiMode.ANALYZE_ONLY to "Solo guardare", AiMode.ASSISTED to "Chiede prima", AiMode.AUTONOMOUS to "Azioni sicure da sola")

/**
 * Settings (2.11.2): the app's and Aurora's settings on one page. Main list with search and quick switches; each page
 * shows the everyday choices and keeps the technical ones behind "Mostra le impostazioni avanzate". Phone: one page at
 * a time with a back arrow. Tablet or a wide window: list on the left, the open page on the right. Changes are saved
 * by themselves (keys have their own button). [start] opens a page directly (Aurora's gear opens Cervello); [onClose]
 * then leaves Settings from that page's back arrow.
 */
@Composable
fun SettingsScreen(
    onPair: () -> Unit, onDiagnostics: () -> Unit, onGit: () -> Unit, onSmartHome: () -> Unit = {}, onJarvis: () -> Unit = {},
    onPlugins: () -> Unit = {}, start: SettingsPage = SettingsPage.HOME, onClose: (() -> Unit)? = null,
) {
    val c = LocalContainer.current
    val s by c.settings.state.collectAsStateWithLifecycle()
    var pageName by rememberSaveable { mutableStateOf(start.name) }
    val page = SettingsPage.valueOf(pageName)
    var query by rememberSaveable { mutableStateOf("") }
    var advanced by rememberSaveable { mutableStateOf(false) }
    val aurora = rememberAuroraSettings()
    val accounts = rememberAccountStatuses()
    val speak by c.jarvis.voice.speakReplies.collectAsState()
    val wake by c.jarvis.wakeWord.collectAsStateWithLifecycle()
    val cloud by c.jarvis.voice.cloudPreset.collectAsState()
    val connection by c.events.state.collectAsStateWithLifecycle()

    fun open(p: SettingsPage) { pageName = p.name; query = "" }
    fun openEntry(e: SettingsEntry) {
        when (e.tool) {
            SettingsTool.SMART_HOME -> onSmartHome()
            SettingsTool.PLUGINS -> onPlugins()
            SettingsTool.DIAGNOSTICS -> onDiagnostics()
            SettingsTool.GIT -> onGit()
            null -> e.page?.let { if (e.advanced) advanced = true; open(it) }
        }
    }
    val back: () -> Unit = { if (onClose != null && page == start) onClose() else open(SettingsPage.HOME) }

    val summary = SettingsSummary(
        text = mapOf(
            SettingsPage.ACCOUNTS to "PC, ChatGPT, Google, Spotify, casa, fuori casa",
            SettingsPage.BRAIN to if (aurora.loaded) aurora.chain(accounts.chatGpt?.let { (it["connected"] as? JsonPrimitive)?.booleanOrNull } == true) else "Collega il PC per vederlo",
            SettingsPage.VOICE to (cloud?.label ?: "Voce del telefono") + if (wake) " · «Aurora, svegliati»" else "",
            SettingsPage.PERMISSIONS to (AI_MODES.firstOrNull { it.first == s.aiPolicy.mode }?.second ?: "") + if (aurora.loaded && !aurora.enabled) " · Aurora spenta" else "",
            SettingsPage.MEMORY to aurora.notesInUse.ifBlank { "Appunti in una cartella del PC" },
            SettingsPage.APPEARANCE to "Tema " + themeLabel(s.theme).lowercase(),
            SettingsPage.UPDATES to "App ${c.updater.installedVersion}",
        ),
        accountsBadge = when {
            s.pcs.isEmpty() -> "Collega il PC"
            connection != ConnectionState.CONNECTED -> "PC non connesso"
            else -> accounts.problems().takeIf { it > 0 }?.let { "$it da controllare" }
        },
    )

    rememberSettingsWide { wide ->
        BackHandler(enabled = !wide && page != SettingsPage.HOME && !(onClose != null && page == start)) { open(SettingsPage.HOME) }
        val detailPage = if (page == SettingsPage.HOME) SettingsPage.ACCOUNTS else page
        SettingsLayout(
            wide, showDetail = page != SettingsPage.HOME,
            list = {
                SettingsHome(summary, query, { query = it }, ::openEntry, selected = if (wide) detailPage else null) {
                    SettingsSwitchRow("Aurora attiva", if (aurora.loaded) "Il PC risponde alle tue richieste" else "Collega il PC per cambiarlo",
                        aurora.enabled, { aurora.enabled = it }, enabled = aurora.loaded)
                    RowDivider()
                    SettingsSwitchRow("Risposte ad alta voce", "Aurora legge le risposte su questo dispositivo", speak, { c.jarvis.voice.setSpeakReplies(it) })
                }
            },
            detail = {
                val shown = if (wide) detailPage else page
                val onBack = if (wide) null else back
                key(shown) {
                    when (shown) {
                        SettingsPage.HOME -> Unit
                        SettingsPage.ACCOUNTS -> AccountsPage(accounts, onBack, advanced, { advanced = !advanced }, onPair, onSmartHome)
                        SettingsPage.BRAIN -> AuroraBrainPage(aurora, onBack, advanced, { advanced = !advanced }) { AppAiSettings() }
                        SettingsPage.VOICE -> AuroraVoicePage(onBack)
                        SettingsPage.PERMISSIONS -> PermissionsPage(aurora, onBack, advanced, { advanced = !advanced })
                        SettingsPage.MEMORY -> AuroraMemoryPage(aurora, onBack)
                        SettingsPage.APPEARANCE -> AppearancePage(onBack)
                        SettingsPage.BACKUP -> BackupPage(onBack)
                        SettingsPage.NOTIFICATIONS -> NotificationsPage(onBack)
                        SettingsPage.NEW_DEVICE -> SettingsPageScaffold(shown, onBack, false, {}) { SettingsSection("") { SettingsBlock { NewDeviceCard(embedded = true) } } }
                        SettingsPage.UPDATES -> SettingsPageScaffold(shown, onBack, false, {}) { SettingsSection("") { SettingsBlock { UpdatesCard(embedded = true) } } }
                    }
                }
            },
        )
    }
}

private fun themeLabel(t: ThemeMode) = when (t) { ThemeMode.DARK -> "Scuro"; ThemeMode.LIGHT -> "Chiaro"; ThemeMode.SYSTEM -> "Come il sistema" }

/** Sign-in state of the services in "Account e collegamenti", read once from the PC and kept up to date by the rows. */
@Stable
class AccountStatuses {
    var chatGpt by mutableStateOf<JsonObject?>(null)
    var google by mutableStateOf<JsonObject?>(null)
    var spotify by mutableStateOf<JsonObject?>(null)
    var smart by mutableStateOf<SmartAccounts?>(null)

    /** Services that need a look: a sign-in that failed or a paused plan. Services never linked don't count. */
    fun problems(): Int = listOf(chatGpt, google, spotify).count { o ->
        val st = auroraAccountStatus(o)
        st != null && (st.tone == Tone.ERROR || st.tone == Tone.WARN)
    }
}

@Composable
private fun rememberAccountStatuses(): AccountStatuses {
    val c = LocalContainer.current
    val st = remember { AccountStatuses() }
    val connection by c.events.state.collectAsStateWithLifecycle()
    LaunchedEffect(connection) {
        if (connection != ConnectionState.CONNECTED) return@LaunchedEffect
        c.jarvis.chatGptStatus().onSuccess { st.chatGpt = it }
        c.jarvis.googleStatus().onSuccess { st.google = it }
        c.jarvis.spotifyStatus().onSuccess { st.spotify = it }
        runCatching { c.agent()?.smartAccounts() }.getOrNull()?.let { st.smart = it }
    }
    return st
}

/** Settings → Account e collegamenti: every PC and service with its state; a tap opens its sign-in right there. */
@Composable
private fun AccountsPage(
    st: AccountStatuses, onBack: (() -> Unit)?, showAdvanced: Boolean, onToggleAdvanced: () -> Unit,
    onPair: () -> Unit, onSmartHome: () -> Unit,
) {
    val c = LocalContainer.current
    val s by c.settings.state.collectAsStateWithLifecycle()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val remote by c.remoteAccess.collectAsStateWithLifecycle()
    val phoneSpotify by c.spotify.connected.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    var open by rememberSaveable { mutableStateOf<String?>(null) }
    var forgetting by remember { mutableStateOf<PairedPc?>(null) }
    fun expanded(id: String) = open == id
    fun expand(id: String, on: Boolean) { open = if (on) id else null }

    SettingsPageScaffold(SettingsPage.ACCOUNTS, onBack, showAdvanced, onToggleAdvanced, advancedCount = 1,
        advanced = {
            SettingsSection("Il tuo PC", SectionKind.ADVANCED) {
                SettingsBlock {
                    Text("Aggiorna i dati del PC ogni ${s.hardwareIntervalMs / 1000.0} s", style = MaterialTheme.typography.bodyMedium)
                    Slider(s.hardwareIntervalMs.toFloat(), { v -> scope.launch { c.settings.update { it.copy(hardwareIntervalMs = (v / 500).toInt() * 500) } } },
                        valueRange = 1000f..30000f, onValueChangeFinished = { c.connect() })
                }
            }
        },
    ) {
        SettingsSection("Il tuo PC") {
            if (s.pcs.isEmpty()) SettingsNote("Nessun PC collegato: collega il PC per usare Aurora e i comandi.")
            s.pcs.forEachIndexed { i, pc ->
                if (i > 0) RowDivider()
                val active = pc.agentId == s.activePc?.agentId
                val id = "pc-" + pc.agentId
                SettingsAccountRow(pc.name.take(1).uppercase(), pc.name, (if (active) "In uso · " else "") + "${pc.host}:${pc.port}",
                    status = when {
                        !active -> null
                        connection == ConnectionState.CONNECTED -> SettingStatus("Connesso", Tone.OK)
                        else -> SettingStatus("Non connesso", Tone.WARN)
                    },
                    expanded = expanded(id), onExpand = { expand(id, it) }) {
                    Text("Impronta del certificato ${pc.certificateSha256?.take(12) ?: "?"}…", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (!active) OutlinedButton(onClick = { scope.launch { c.setActive(pc) } }) { Text("Usa questo PC") }
                        TextButton(onClick = { forgetting = pc }) { Text("Dimentica", color = Tokens.danger) }
                    }
                }
            }
            RowDivider()
            SettingsButton(if (s.pcs.isEmpty()) "Collega il PC" else "Collega un altro PC", onPair, if (s.pcs.isEmpty()) ButtonKind.PRIMARY else ButtonKind.PLAIN)
        }
        val pcReady = connection == ConnectionState.CONNECTED
        SettingsSection("Servizi di Aurora") {
            if (!pcReady) { SettingsNote("Gli account di Aurora stanno sul PC: collega il PC per vederli."); RowDivider() }
            SettingsAccountRow("C", "ChatGPT", "Il tuo piano, primo motore di Aurora", auroraAccountStatus(st.chatGpt),
                expanded = expanded("chatgpt") && pcReady, onExpand = { expand("chatgpt", it) }) { ChatGptAccount { st.chatGpt = it } }
            RowDivider()
            SettingsAccountRow("G", "Google", "Gmail e Calendario", auroraAccountStatus(st.google),
                expanded = expanded("google") && pcReady, onExpand = { expand("google", it) }) { GoogleAccountCard(embedded = true) { st.google = it } }
            RowDivider()
            SettingsAccountRow("S", "Spotify", "Musica con Aurora · volume dal telefono" + if (phoneSpotify) " (collegato)" else "", auroraAccountStatus(st.spotify),
                expanded = expanded("spotify"), onExpand = { expand("spotify", it) }) {
                Text("Per Aurora (sul PC)", style = MaterialTheme.typography.labelLarge)
                if (pcReady) SpotifyAuroraAccount { st.spotify = it } else Text("Collega il PC.", style = MaterialTheme.typography.bodySmall)
                Text("Volume e posizione nel brano (questo dispositivo)", style = MaterialTheme.typography.labelLarge, modifier = Modifier.padding(top = 12.dp))
                SpotifySettingsCard(embedded = true)
            }
        }
        SettingsSection("Casa") {
            val smart = st.smart
            SettingsAccountRow("S", "Smart Life", smart?.smartLife?.username?.let { "Account $it" } ?: "Luci e prese Tuya / Smart Life",
                smart?.let { if (it.smartLife.configured) SettingStatus("Collegato", Tone.OK) else SettingStatus("Non collegato", Tone.OFF) },
                action = "Apri", onAction = onSmartHome)
            RowDivider()
            SettingsAccountRow("T", "Tapo", smart?.tapo?.email ?: "Prese e lampadine TP-Link",
                smart?.let { if (it.tapo.configured) SettingStatus("Collegato", Tone.OK) else SettingStatus("Non collegato", Tone.OFF) },
                action = "Apri", onAction = onSmartHome)
            RowDivider()
            SettingsNote("Broadlink, Magic Home e Surplife si trovano da soli sulla rete di casa, senza account: aggiungili da Casa smart.")
        }
        SettingsSection("Fuori casa") {
            val r = remote
            SettingsAccountRow("T", "Tailscale", "Aurora e PC anche fuori casa",
                when {
                    r == null -> null
                    !r.enabled -> SettingStatus("Spento", Tone.OFF)
                    !r.tailscaleConnected -> SettingStatus("Da fare", Tone.WARN)
                    else -> SettingStatus("Pronto", Tone.OK)
                },
                expanded = expanded("tailscale"), onExpand = { expand("tailscale", it) }) {
                if (s.activePc == null) Text("Collega prima il PC.", style = MaterialTheme.typography.bodySmall)
                RemoteAccessCard(embedded = true)
            }
        }
    }

    forgetting?.let { pc ->
        AlertDialog(onDismissRequest = { forgetting = null }, title = { Text("Dimenticare ${pc.name}?") },
            text = { Text("Il token di accesso viene cancellato da questo dispositivo. Puoi revocarlo anche sul PC.") },
            confirmButton = { TextButton(onClick = { scope.launch { c.forget(pc) }; forgetting = null }) { Text("Dimentica", color = Tokens.danger) } },
            dismissButton = { TextButton(onClick = { forgetting = null }) { Text("Annulla") } })
    }
}

/** Settings → Aurora → Cosa può fare: Aurora on/off, the PC's rules (Aurora and the app's chat), the app chat's level. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun PermissionsPage(aurora: AuroraSettingsState, onBack: (() -> Unit)?, showAdvanced: Boolean, onToggleAdvanced: () -> Unit) {
    val c = LocalContainer.current
    val s by c.settings.state.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var sec by remember { mutableStateOf<SecurityOptions?>(null) }
    LaunchedEffect(Unit) { sec = runCatching { c.agent()?.security() }.getOrNull() }
    fun update(block: (com.pcc.app.data.AppSettings) -> com.pcc.app.data.AppSettings) = scope.launch {
        c.settings.update(block); c.engine.policy = c.settings.current.aiPolicy
    }

    SettingsPageScaffold(SettingsPage.PERMISSIONS, onBack, showAdvanced, onToggleAdvanced, advancedCount = 1,
        advanced = {
            SettingsSection("Categorie della chat AI", SectionKind.ADVANCED) {
                SettingsNote("Cosa può usare la chat AI dell'app. Nessuna scelta = tutte.")
                SettingsBlock {
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        AI_CATEGORIES.forEach { cat ->
                            val on = cat in s.aiPolicy.allowedCategories
                            FilterChip(on, { update { st -> st.copy(aiPolicy = st.aiPolicy.copy(allowedCategories = if (on) st.aiPolicy.allowedCategories - cat else st.aiPolicy.allowedCategories + cat)) } },
                                { Text(cat) })
                        }
                    }
                }
            }
        },
        danger = {
            SettingsButton("Revoca tutti i permessi", {
                update { it.copy(aiPolicy = it.aiPolicy.copy(mode = AiMode.DISABLED)) }
                scope.launch {
                    runCatching { c.agent()?.let { a -> sec = a.updateSecurity(a.security().copy(aiEnabled = false)) } }
                    snackbar.showSnackbar("Permessi dell'AI revocati su questo dispositivo e sul PC")
                }
            }, ButtonKind.DANGER)
        },
    ) {
        SettingsSection("Aurora") {
            SettingsSwitchRow("Aurora attiva", if (aurora.loaded) "Se spenta, il PC non risponde alle richieste" else "Collega il PC per cambiarlo",
                aurora.enabled, { aurora.enabled = it }, enabled = aurora.loaded)
        }
        SettingsSection("Sul PC") {
            SettingsNote("Il PC applica queste regole a Aurora e alla chat AI, anche se il telefono sbaglia.")
            val cur = sec
            if (cur == null) SettingsNote("Collega il PC per vederle.")
            else {
                RowDivider()
                SettingsSwitchRow("AI consentita sul PC", "Spenta: né Aurora né la chat possono comandare il PC", cur.aiEnabled, { on ->
                    scope.launch { sec = c.agent()?.updateSecurity(cur.copy(aiEnabled = on)) ?: sec }
                })
                RowDivider()
                SettingsSwitchRow("Solo lettura", "L'AI guarda (stato, elenchi) ma non cambia niente", cur.aiReadOnly, { on ->
                    scope.launch { sec = c.agent()?.updateSecurity(cur.copy(aiReadOnly = on)) ?: sec }
                })
            }
        }
        SettingsSection("Chat AI dell'app") {
            SettingsChoiceRow("Cosa può fare", "Vale per i comandi che la scheda AI di questo dispositivo manda al PC",
                AI_MODES.map { it.second }, AI_MODES.indexOfFirst { it.first == s.aiPolicy.mode }.coerceAtLeast(0),
                { i -> update { it.copy(aiPolicy = it.aiPolicy.copy(mode = AI_MODES[i].first)) } })
        }
    }
}

/**
 * The app's own AI chat (scheda AI): service, model, endpoint and key on this device. Under Cervello → avanzate,
 * since Aurora is the assistant used every day.
 */
@Composable
private fun ColumnScope.AppAiSettings() {
    val c = LocalContainer.current
    val s by c.settings.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    val snackbar = LocalSnackbar.current
    var apiKey by remember(s.ai.provider) { mutableStateOf("") }
    var model by remember(s.ai.provider, s.ai.model) { mutableStateOf(s.ai.model) }
    var baseUrl by remember(s.ai.provider, s.ai.baseUrl) { mutableStateOf(s.ai.baseUrl) }
    SettingsNote("La scheda AI dell'app usa un suo servizio, separato da Aurora. Chiave e impostazioni restano su questo dispositivo.")
    SettingsChoiceRow("Servizio", null, ProviderType.entries.map { it.label }, ProviderType.entries.indexOf(s.ai.provider), { i ->
        scope.launch { c.settings.update { it.copy(ai = AiSettings(ProviderType.entries[i])) } }
    })
    SettingsBlock {
        OutlinedTextField(model, { model = it }, label = { Text("Modello") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        ModelPicker(s.ai.copy(baseUrl = baseUrl.trim().ifBlank { s.ai.baseUrl }), apiKey.trim().ifBlank { null }) { picked ->
            model = picked
            scope.launch { c.settings.update { it.copy(ai = it.ai.copy(model = picked)) }; snackbar.showSnackbar("Modello: $picked") }
        }
        OutlinedTextField(baseUrl, { baseUrl = it }, label = { Text("Indirizzo") }, singleLine = true, modifier = Modifier.fillMaxWidth())
        if (s.ai.provider.needsKey) {
            val hasKey = c.secrets.has(SecretStore.aiKey(s.ai.provider.name))
            OutlinedTextField(apiKey, { apiKey = it }, label = { Text(if (hasKey) "Chiave API (salvata: scrivi per sostituirla)" else "Chiave API") }, singleLine = true,
                visualTransformation = PasswordVisualTransformation(), modifier = Modifier.fillMaxWidth())
        } else Text("Modello locale: le richieste restano nella tua rete.", style = MaterialTheme.typography.bodySmall, color = Tokens.ok)
        Text("Token massimi in risposta: ${s.ai.maxTokens}", style = MaterialTheme.typography.bodyMedium)
        Slider(s.ai.maxTokens.toFloat(), { v -> scope.launch { c.settings.update { it.copy(ai = it.ai.copy(maxTokens = (v / 500).toInt() * 500)) } } }, valueRange = 1000f..32000f)
        Button(onClick = {
            if (apiKey.isNotBlank()) c.secrets.put(SecretStore.aiKey(s.ai.provider.name), apiKey.trim())
            apiKey = ""
            scope.launch { c.settings.update { it.copy(ai = it.ai.copy(model = model.trim(), baseUrl = baseUrl.trim())) }; snackbar.showSnackbar("Chat AI salvata") }
        }) { Text("Salva chat AI") }
    }
}

/** Settings → App → Aspetto. */
@Composable
private fun AppearancePage(onBack: (() -> Unit)?) {
    val c = LocalContainer.current
    val s by c.settings.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    val themes = listOf(ThemeMode.DARK, ThemeMode.LIGHT, ThemeMode.SYSTEM)
    SettingsPageScaffold(SettingsPage.APPEARANCE, onBack, false, {}) {
        SettingsSection("Aspetto") {
            SettingsChoiceRow("Tema", null, themes.map(::themeLabel), themes.indexOf(s.theme).coerceAtLeast(0), { i ->
                scope.launch { c.settings.update { it.copy(theme = themes[i]) } }
            })
            RowDivider()
            SettingsBlock {
                Text("Colore principale", style = MaterialTheme.typography.bodyLarge)
                ColorPicker(s.accent) { hex -> scope.launch { c.settings.update { it.copy(accent = hex) } } }
            }
            RowDivider()
            SettingsSwitchRow("Animazioni leggere", "Linea di scansione della mappa, impulso della posizione, anello del brano. Spente: tutto fermo.",
                s.hudEffects, { on -> scope.launch { c.settings.update { it.copy(hudEffects = on) } } })
        }
        SettingsSection("Schermo") {
            SettingsSwitchRow("Schermo sempre acceso", "Con l'app aperta il telefono non va mai in stand-by. Se non lo tocchi la luminosità scende al minimo; al primo tocco torna al massimo.",
                s.keepScreenOn, { on -> scope.launch { c.settings.update { it.copy(keepScreenOn = on) } } })
            if (s.keepScreenOn) {
                RowDivider()
                val choices = com.pcc.app.ScreenAwake.DIM_CHOICES
                SettingsChoiceRow("Abbassa la luminosità dopo", "Tempo senza toccare lo schermo. Il tocco che lo riaccende non preme niente.",
                    choices.map(com.pcc.app.ScreenAwake::label), choices.indexOf(s.dimAfterSeconds), { i ->
                        scope.launch { c.settings.update { it.copy(dimAfterSeconds = choices[i]) } }
                    })
            }
        }
    }
}

/** Settings → App → Home e backup: export, import, automatic backups, reset. */
@Composable
private fun BackupPage(onBack: (() -> Unit)?) {
    val c = LocalContainer.current
    val s by c.settings.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    val snackbar = LocalSnackbar.current
    val context = LocalContext.current
    var importing by remember { mutableStateOf<WorkspaceBundle?>(null) }
    var resetting by remember { mutableStateOf(false) }
    val exporter = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/json")) { uri: Uri? ->
        uri ?: return@rememberLauncherForActivityResult
        scope.launch {
            runCatching {
                val text = WorkspaceTransfer.export(c.workspace.current, PortableSettings(s.ai.provider.name, s.ai.model, s.ai.baseUrl, s.aiPolicy.mode.name, s.theme.name,
                    s.pcs.map { PortablePc(it.name, it.host, it.port, it.certificateSha256) }), "0.1.0", Instant.now().toString())
                context.contentResolver.openOutputStream(uri)?.use { it.write(text.toByteArray()) }
            }.onSuccess { snackbar.showSnackbar("Home esportata (chiavi e token non vengono mai inclusi)") }
                .onFailure { snackbar.showSnackbar(it.message ?: "Esportazione non riuscita") }
        }
    }
    val importer = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri: Uri? ->
        uri ?: return@rememberLauncherForActivityResult
        runCatching { WorkspaceTransfer.import(context.contentResolver.openInputStream(uri)!!.use { it.readBytes().decodeToString() }) }
            .onSuccess { importing = it }.onFailure { scope.launch { snackbar.showSnackbar(it.message ?: "Importazione non riuscita") } }
    }
    val backups = remember(s) { c.workspaceStore.listBackups() }

    SettingsPageScaffold(SettingsPage.BACKUP, onBack, false, {},
        danger = { SettingsButton("Torna alla Home predefinita", { resetting = true }, ButtonKind.DANGER) }) {
        SettingsSection("La tua Home") {
            SettingsNote("Sposta sezioni, pulsanti, macro e impostazioni non segrete su un altro dispositivo. Chiavi e password non vengono mai esportate.")
            SettingsButton("Esporta", { exporter.launch("pc-control-center-workspace.json") })
            SettingsButton("Importa", { importer.launch(arrayOf("application/json", "*/*")) })
        }
        SettingsSection("Backup automatici") {
            if (backups.isEmpty()) SettingsNote("Nessun backup ancora: ne viene fatto uno prima di ogni importazione o ripristino.")
            backups.take(5).forEachIndexed { i, f ->
                if (i > 0) RowDivider()
                SettingsAccountRow("B", f.nameWithoutExtension, null, null, action = "Ripristina", onAction = {
                    runCatching { c.workspace.replaceAll(com.pcc.core.model.ActionJson.json.decodeFromString(com.pcc.core.model.Workspace.serializer(), f.readText())) }
                        .onSuccess { scope.launch { snackbar.showSnackbar("Ripristinato ${f.name}") } }
                })
            }
        }
    }

    importing?.let { b ->
        AlertDialog(onDismissRequest = { importing = null }, title = { Text("Sostituire la Home?") },
            text = { Text("Importo ${b.workspace.sections.size} sezioni e ${b.workspace.macros.size} macro esportate il ${b.exportedAt}. Prima faccio un backup di quella attuale. I PC vanno ricollegati (i token non vengono esportati).") },
            confirmButton = { TextButton(onClick = {
                scope.launch {
                    c.workspaceStore.backup(c.workspace.current)
                    c.workspace.replaceAll(b.workspace)
                    c.settings.update { st ->
                        st.copy(ai = b.settings.aiProvider?.let { p -> runCatching { ProviderType.valueOf(p) }.getOrNull() }?.let { AiSettings(it, b.settings.aiModel ?: it.defaultModel, b.settings.aiBaseUrl ?: it.defaultBaseUrl) } ?: st.ai)
                    }
                    snackbar.showSnackbar("Home importata")
                }
                importing = null
            }) { Text("Importa") } },
            dismissButton = { TextButton(onClick = { importing = null }) { Text("Annulla") } })
    }
    if (resetting) AlertDialog(onDismissRequest = { resetting = false }, title = { Text("Tornare alla Home predefinita?") },
        text = { Text("Rimette le sezioni predefinite. Prima faccio un backup di quella attuale.") },
        confirmButton = { TextButton(onClick = { scope.launch { c.workspaceStore.backup(c.workspace.current); c.workspace.replaceAll(DefaultWorkspace.create()) }; resetting = false }) { Text("Ripristina", color = Tokens.danger) } },
        dismissButton = { TextButton(onClick = { resetting = false }) { Text("Annulla") } })
}
