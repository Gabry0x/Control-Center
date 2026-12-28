package com.pcc.app

import android.content.Context
import android.os.Build
import com.pcc.app.data.DiagnosticsLog
import com.pcc.app.data.FileConversationStore
import com.pcc.app.data.FileWorkspaceStore
import com.pcc.app.data.SecretStore
import com.pcc.app.data.SettingsStore
import com.pcc.app.net.AgentHttp
import com.pcc.app.net.ConnectionState
import com.pcc.app.net.EventsClient
import com.pcc.app.net.OkHttpTransport
import com.pcc.core.agent.AgentClient
import com.pcc.core.agent.PairedPc
import com.pcc.core.ai.AiAssistant
import com.pcc.core.ai.createProvider
import com.pcc.core.engine.ActionEngine
import com.pcc.core.engine.ConfirmationRequest
import com.pcc.core.engine.Confirmer
import com.pcc.core.engine.LocalHandlers
import com.pcc.core.engine.PluginHandlers
import com.pcc.core.engine.RemoteExecutor
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionSource
import com.pcc.core.model.ActionTypeDescriptor
import com.pcc.core.workspace.WorkspaceRepository
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.debounce
import kotlinx.coroutines.flow.emitAll
import kotlinx.coroutines.launch
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.distinctUntilChanged
import java.io.File

/** How the phone reaches the active PC: home network, or Tailscale when away ("access from outside home"). */
enum class ConnectionRoute { HOME, AWAY }

data class PendingConfirmation(val request: ConfirmationRequest, val answer: CompletableDeferred<Boolean>)

/** Manual dependency container: one instance per process, created by [PccApplication]. */
class AppContainer(context: Context) {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val dir: File = context.filesDir

    val secrets = SecretStore(context)
    val settings = SettingsStore(dir)
    val workspaceStore = FileWorkspaceStore(dir)
    val workspace = WorkspaceRepository(workspaceStore, scope)
    val diagnostics = DiagnosticsLog(dir)
    /** Section the Sections tab should open next (set by Home shortcuts, consumed by the workspace screen). */
    val sectionRequest = MutableStateFlow<String?>(null)
    /** A note picked on the Home graph, shown by the Note tab when it opens. */
    val noteRequest = MutableStateFlow<String?>(null)
    /** Spotify Web API login (volume of the Spotify app itself, seek). */
    val spotify = com.pcc.app.data.SpotifyAccount(secrets, settings, OkHttpTransport(AgentHttp.public))
    /** This phone's own Smart Life login: lights and plugs without the PC (PC off, away from home). */
    val smartLife = com.pcc.app.data.SmartLifePhone(secrets, OkHttpTransport(AgentHttp.public))
    val events = EventsClient(scope)
    /** App and agent updates, served by the agent from the GitHub releases. */
    val updater = com.pcc.app.data.AppUpdater(context.applicationContext, diagnostics)
    /** Phone position and country outlines for the holographic map. */
    val geo = com.pcc.app.data.GeoRepository(context.applicationContext, settings)
    val weather = com.pcc.app.data.WeatherRepository(settings)
    /** Notifications from the PC with the app closed (Firebase of the user's project, encrypted for this phone). */
    val push = com.pcc.app.features.push.PushManager(context.applicationContext, secrets) { diagnostics.info("push", it) }
    private val _pushStatus = MutableStateFlow<com.pcc.core.push.PushStatus?>(null)
    /** The active PC's notification settings (null: not read yet, or an older agent). */
    val pushStatus: StateFlow<com.pcc.core.push.PushStatus?> = _pushStatus.asStateFlow()

    private val _pending = MutableStateFlow<PendingConfirmation?>(null)
    /** The confirmation dialog currently waiting for the user (shown by the root composable). */
    val pending: StateFlow<PendingConfirmation?> = _pending.asStateFlow()

    private val confirmer = Confirmer { request ->
        val deferred = CompletableDeferred<Boolean>()
        _pending.value = PendingConfirmation(request, deferred)
        try { deferred.await() } finally { _pending.value = null }
    }

    private val appContext = context.applicationContext
    private val _route = MutableStateFlow(ConnectionRoute.HOME)
    /** Route of the current connection: the top bar shows a "da remoto" badge when it is [ConnectionRoute.AWAY]. */
    val route: StateFlow<ConnectionRoute> = _route.asStateFlow()
    private val _remoteAccess = MutableStateFlow<com.pcc.core.agent.RemoteAccessStatus?>(null)
    /** "Access from outside home" as reported by the active PC (null: not read yet, or an older agent). */
    val remoteAccess: StateFlow<com.pcc.core.agent.RemoteAccessStatus?> = _remoteAccess.asStateFlow()

    private var client: AgentClient? = null
    private var clientPc: PairedPc? = null
    private var clientToken: String? = null
    fun agent(): AgentClient? = client

    fun checkUpdates() = scope.launch { client?.let { updater.check(it) } }
    /** Downloads the APK from the PC and opens the Android installer; returns the message to show. */
    suspend fun installAppUpdate(): Result<String> {
        val agent = client ?: return Result.failure(IllegalStateException("Nessun PC collegato"))
        return updater.downloadAndInstall(agent, clientPc!!, clientToken!!)
    }

    /** Engine → whichever PC is active now. */
    private val remote = object : RemoteExecutor {
        override suspend fun execute(action: ActionDefinition, source: ActionSource, confirmationToken: String?): ActionResult {
            val agent = client ?: return ActionResult.fail("No PC paired. Pair one in Settings → PCs.")
            return agent.execute(action, source, confirmationToken)
        }
        override suspend fun descriptors(): List<ActionTypeDescriptor> = client?.descriptors() ?: emptyList()
    }

    val engine = ActionEngine(remote, confirmer, log = diagnostics)
    /** Application icons fetched from the PC (Applicazioni attive, Spotify). */
    val appIcons = com.pcc.app.ui.components.AppIconCache(engine, scope)
    /** JARVIS runs on the PC (Gemini); this mirrors it, sends requests and speaks the answers with the phone's voice. */
    val jarvis = com.pcc.app.features.jarvis.JarvisController({ client }, events, scope, com.pcc.app.features.jarvis.PhoneVoice(context), com.pcc.app.features.jarvis.VoiceInput(context),
        log = { diagnostics.info("aurora", it) },
        place = {
            val s = settings.current
            val zone = java.util.TimeZone.getDefault().id
            val zoneCountry = runCatching { android.icu.util.TimeZone.getRegion(zone) }.getOrNull()?.takeIf { it.length == 2 }
            com.pcc.core.weather.Weather.query(com.pcc.core.geo.GeoPolicy.effective(s.location, s.manualCountry), zone, zoneCountry)
                ?.let(com.pcc.core.weather.Weather::auroraPlace)
        }).also { j ->
        j.onWakeWordChanged = { on -> com.pcc.app.features.jarvis.AuroraListenService.sync(context, on) }
        // "Dati sensibili": ChatGPT is not available and Aurora waits for a yes before using another service.
        j.onConfirmationRequested = { r -> com.pcc.app.features.jarvis.AuroraNotices.confirmation(context, r) }
    }
    val localHandlers = LocalHandlers(workspace, { engine })
    /** Settings copy on the PC for a new phone or tablet, and its import on a fresh install. */
    val profiles = com.pcc.app.data.ProfileSync(context.applicationContext, settings, workspace, secrets, { jarvis.voice }, log = { diagnostics.info("profile", it) })
    /** The PC keeps a copy of the macros so Aurora and the command center can run them there. */
    private val macroSync = com.pcc.core.macros.MacroSync { diagnostics.info("macros", it) }
    /** Aurora OS command center: the PC plans, checks and runs each command; the app shows plan, confirmation and result. */
    val commands = com.pcc.core.commands.CommandCenterController { agent()?.commands }
    /** The PC's ambienti (Aurora OS tab → Ambienti). */
    val ambienti = com.pcc.core.commands.AmbientiController { agent()?.ambienti }
    /** File search on the PC (Aurora OS tab → File). */
    val files = com.pcc.core.commands.FileSearchController { agent()?.files }
    /** Documents read and worked on by the PC's local model (Aurora OS tab → Documenti). */
    val documents = com.pcc.core.commands.DocumentsController({ agent()?.documents }, { agent()?.files }, { agent()?.projects })
    /** Aurora's memory notes on the PC (Aurora OS tab → Memoria). */
    val memory = com.pcc.core.commands.MemoryController { agent()?.memory }
    /** Projects and tasks on the PC (Aurora OS tab → Progetti). */
    val projects = com.pcc.core.commands.ProjectsController({ agent()?.projects })
    val fridge = com.pcc.core.commands.FridgeController({ agent()?.fridge })
    /** Study and work plans (Aurora OS tab → Piani, and the cards in Aurora's chat). */
    val plans = com.pcc.core.commands.PlansController { agent()?.plans }
    val circuits = com.pcc.core.commands.CircuitsController({ agent()?.circuits })
    /** Posta, calendario, note e promemoria for the Home and the Note tab. */
    val home = com.pcc.core.home.HomeFeed({ agent() })

    private val _profileImported = MutableStateFlow<String?>(null)
    /** Name of the device whose settings were just copied here (shown once by the root composable), else null. */
    val profileImported: StateFlow<String?> = _profileImported.asStateFlow()
    fun profileNoticeShown() { _profileImported.value = null }

    private fun syncProfile() = scope.launch {
        val agent = client ?: return@launch
        val pcId = settings.current.activePc?.agentId ?: return@launch
        runCatching { profiles.onConnected(agent, pcId) }
            .onSuccess { from -> if (from != null) { engine.policy = settings.current.aiPolicy; _profileImported.value = from } }
            .onFailure { diagnostics.info("profile", "Settings from another device not read yet: ${it.message}") }
    }

    /** Pairing link for another phone or tablet, shown as a QR code (Settings → Aggiungi un altro dispositivo). */
    suspend fun pairInvite(): Result<com.pcc.core.transfer.PairInvite> {
        val agent = client ?: return Result.failure(IllegalStateException("Nessun PC collegato"))
        return runCatching { agent.pairInvite() }
    }

    val assistant = AiAssistant(engine, {
        val s = settings.current.ai
        createProvider(s, secrets.get(SecretStore.aiKey(s.provider.name)), OkHttpTransport(AgentHttp.public))
    }, FileConversationStore(dir))

    init {
        engine.registerAll(localHandlers.all())
        engine.registerAll(PluginHandlers { client }.all())
        localHandlers.aiRunner = com.pcc.core.engine.AiPromptRunner { prompt -> ActionResult.ok(assistant.send(prompt)) }
        // Every (re)connection of the live channel reloads the PC's action types: the first load may have failed while
        // the PC was unreachable, and modules may have been enabled or updated in the meantime.
        scope.launch {
            events.state.collect { state ->
                if (state == ConnectionState.CONNECTED) {
                    engine.refreshRemote().onFailure { diagnostics.info("connection", "Cannot load the PC actions: ${it.message}") }
                    client?.let { updater.refresh(it) }
                    learnRemoteAccess()
                    syncPush()
                    syncProfile()
                    settings.current.activePc?.agentId?.let(macroSync::onConnected)
                    syncMacros()
                }
            }
        }
        watchProfileChanges()
        watchMacroChanges()
    }

    /** Registers this phone for the active PC's notifications (when Firebase is set up there) and reads its settings. */
    fun syncPush() = scope.launch {
        val agent = client ?: return@launch
        val pcId = settings.current.activePc?.agentId ?: return@launch
        _pushStatus.value = runCatching { push.sync(agent, pcId) }.onFailure { diagnostics.info("push", "Registrazione notifiche non riuscita: ${it.message}") }.getOrNull()
    }

    /** Runs [call] on the active PC and keeps [pushStatus] up to date with its answer. */
    suspend fun updatePush(call: suspend (com.pcc.core.agent.AgentClient) -> com.pcc.core.push.PushStatus): Result<com.pcc.core.push.PushStatus> {
        val agent = client ?: return Result.failure(IllegalStateException("Nessun PC collegato"))
        return runCatching { call(agent) }.onSuccess { _pushStatus.value = it }
    }

    private fun syncMacros() = scope.launch {
        val agent = client ?: return@launch
        val pcId = settings.current.activePc?.agentId ?: return@launch
        macroSync.sync(pcId, workspace.current.macros) { agent.uploadMacros(it) }
    }

    @OptIn(kotlinx.coroutines.FlowPreview::class)
    private fun watchMacroChanges() {
        scope.launch {
            workspace.state.map { it.macros }.distinctUntilChanged().debounce(2_000).collect {
                if (events.state.value == ConnectionState.CONNECTED) syncMacros()
            }
        }
    }

    /** A changed Home, button, theme or voice is copied to the PC a few seconds later (only when it really changed). */
    @OptIn(kotlinx.coroutines.FlowPreview::class)
    private fun watchProfileChanges() {
        scope.launch {
            kotlinx.coroutines.flow.combine(settings.state, workspace.state, jarvis.voice.cloudPreset, jarvis.voice.speakReplies) { _, _, _, _ -> Unit }
                .debounce(5_000)
                .collect {
                    val agent = client ?: return@collect
                    val pcId = settings.current.activePc?.agentId ?: return@collect
                    if (events.state.value == ConnectionState.CONNECTED) profiles.uploadIfChanged(agent, pcId)
                }
        }
    }

    suspend fun start() {
        watchNetwork()
        settings.load()
        engine.policy = settings.current.aiPolicy
        workspace.load()
        assistant.restore()
        connect()
    }

    /**
     * Live Sonar levels while collected: reopens the agent's level stream after a drop (every 10 s), and emits an
     * empty map while it is unavailable (no PC, old agent, Sonar module off) so the meters fall to zero.
     */
    fun audioLevels(): kotlinx.coroutines.flow.Flow<Map<String, Float>> = kotlinx.coroutines.flow.flow {
        while (true) {
            val pc = clientPc; val token = clientToken
            if (pc != null && token != null) emitAll(com.pcc.app.net.LevelsClient.stream(pc, token))
            emit(emptyMap())
            kotlinx.coroutines.delay(10_000)
        }
    }

    fun connect() {
        appIcons.clear() // icons belong to the PC we were connected to
        _remoteAccess.value = null
        _pushStatus.value = null
        _pcOff.value = null
        val pc = settings.current.activePc ?: run { client = null; clientPc = null; clientToken = null; events.disconnect(); return }
        val token = secrets.get(SecretStore.agentToken(pc.agentId)) ?: run { diagnostics.info("connection", "No token for ${pc.name}"); return }
        clientToken = token
        client = null; clientPc = null // a new pairing may have a new token
        useRoute(pc, pc.host, token)
        events.connect(pc, token, settings.current.hardwareIntervalMs, resolve = { resolveRoute(pc.agentId, token) })
        scope.launch {
            engine.refreshRemote()
                .onSuccess { diagnostics.info("connection", "Connected to ${pc.name}: ${it.size} action types") }
                .onFailure { diagnostics.info("connection", "Cannot reach ${pc.name}: ${it.message}") }
        }
    }

    val connectionState: StateFlow<ConnectionState> get() = events.state

    /** The action types that cannot run now because the main PC is off; null while it is on, or with no server. */
    private val _pcOff = MutableStateFlow<Set<String>?>(null)
    val pcOff: StateFlow<Set<String>?> = _pcOff

    suspend fun refreshMainPc() {
        val agent = client ?: return
        runCatching { agent.mainPc() }.onSuccess { s -> _pcOff.value = if (s.online) null else s.actions.toSet() }
    }

    /** Points the REST client (Aurora, actions, updates, levels) at [address] of [pc]. */
    private fun useRoute(pc: PairedPc, address: String, token: String) {
        val target = pc.copy(host = address)
        if (clientPc != target || client == null)
            client = AgentClient(OkHttpTransport(AgentHttp.client(pc.certificateSha256)), "https://$address:${pc.port}") { token }
        clientPc = target
        _route.value = if (pc.isAway(address)) ConnectionRoute.AWAY else ConnectionRoute.HOME
    }

    /**
     * Before each (re)connection of the live channel: home address first, then a search for a new one on this network,
     * then the Tailscale one (see [chooseRoute]). Each try is short (the home address simply does not answer on mobile
     * data), and the PC must answer with its own identity.
     */
    private suspend fun resolveRoute(agentId: String, token: String): PairedPc {
        var pc = settings.current.pcs.firstOrNull { it.agentId == agentId } ?: error("PC removed")
        val route = com.pcc.core.agent.chooseRoute(pc, reachable = { reachable(pc, it) }, find = {
            runCatching { com.pcc.app.net.Discovery.scan(1500) }.getOrNull()?.firstOrNull { it.agentId == agentId }?.host
        })
        route.newHost?.let { host ->
            diagnostics.info("connection", "${pc.name} has a new home address: $host")
            pc = pc.copy(host = host)
            settings.update { s -> s.copy(pcs = s.pcs.map { if (it.agentId == agentId) it.copy(host = host) else it }) }
        }
        val address = route.address
        if (address != clientPc?.host) diagnostics.info("connection", if (pc.isAway(address)) "Away from home: ${pc.name} via Tailscale ($address)" else "Home network: ${pc.name} ($address)")
        kotlinx.coroutines.withContext(Dispatchers.Main) { useRoute(pc, address, token) }
        return pc.copy(host = address)
    }

    private suspend fun reachable(pc: PairedPc, address: String): Boolean = kotlinx.coroutines.withContext(Dispatchers.IO) {
        val http = AgentHttp.client(pc.certificateSha256).newBuilder()
            .connectTimeout(1500, java.util.concurrent.TimeUnit.MILLISECONDS).callTimeout(4, java.util.concurrent.TimeUnit.SECONDS).build()
        runCatching {
            http.newCall(okhttp3.Request.Builder().url("https://$address:${pc.port}/api/v1/info").build()).execute().use { r ->
                r.isSuccessful && r.body?.string()?.contains(pc.agentId) == true
            }
        }.getOrDefault(false)
    }

    /** Reads the PC's "access from outside home" switch and remembers its Tailscale address for this PC. */
    fun learnRemoteAccess() = scope.launch {
        val agent = client ?: return@launch
        val status = runCatching { agent.remoteAccess() }.getOrNull() ?: return@launch // older agent: nothing to learn
        _remoteAccess.value = status
        val pc = settings.current.activePc ?: return@launch
        val remote = com.pcc.core.agent.rememberedRemoteHost(pc, status)
        if (remote != pc.remoteHost) {
            settings.update { s -> s.copy(pcs = s.pcs.map { if (it.agentId == pc.agentId) it.copy(remoteHost = remote) else it }) }
            diagnostics.info("connection", if (remote == null) "Access from outside home is off on ${pc.name}" else "${pc.name} reachable from outside home via Tailscale ($remote)")
        }
    }

    /** Turns "access from outside home" on or off on the active PC (from Settings). */
    suspend fun setRemoteAccess(enabled: Boolean): Result<com.pcc.core.agent.RemoteAccessStatus> {
        val agent = client ?: return Result.failure(IllegalStateException("Nessun PC collegato"))
        return runCatching { agent.setRemoteAccess(enabled) }.onSuccess { learnRemoteAccess().join() }
    }

    /** Wi-Fi ↔ mobile data: reconnect at once on the best route instead of waiting for the socket to time out. */
    private fun watchNetwork() {
        val cm = appContext.getSystemService(android.net.ConnectivityManager::class.java) ?: return
        var last: android.net.Network? = null
        runCatching {
            cm.registerDefaultNetworkCallback(object : android.net.ConnectivityManager.NetworkCallback() {
                override fun onAvailable(network: android.net.Network) {
                    val changed = last != null && last != network
                    last = network
                    if (changed && settings.current.activePc?.remoteHost != null) scope.launch { events.reconnectNow() }
                    else scope.launch { events.reconnectIfDown() } // the network is back
                }
            })
        }
    }

    /**
     * Pairs with a PC. With a fingerprint from the QR code the certificate is verified immediately;
     * otherwise it is trusted on first use and returned so the UI can show it.
     */
    suspend fun pair(host: String, port: Int, code: String, fingerprint: String?, remoteHost: String? = null): PairedPc {
        var seen: String? = null
        val http = OkHttpTransport(AgentHttp.client(fingerprint) { seen = it })
        val (token, info) = AgentClient(http, "https://$host:$port") { null }.pair(code.trim(), Build.MODEL ?: "Android")
        val fp = fingerprint ?: info.certificateSha256 ?: seen
        require(fp != null && (seen == null || fp.equals(seen, true))) { "The certificate reported by the PC does not match the TLS connection" }
        val pc = PairedPc(info.agentId, info.name, host, port, fp.uppercase(), remoteHost?.takeIf { it.isNotBlank() && it != host })
        secrets.put(SecretStore.agentToken(pc.agentId), token)
        settings.update { s -> s.copy(pcs = s.pcs.filterNot { it.agentId == pc.agentId } + pc, activePcId = pc.agentId) }
        diagnostics.info("pairing", "Paired with ${pc.name} ($host:$port)")
        connect()
        return pc
    }

    suspend fun forget(pc: PairedPc) {
        secrets.put(SecretStore.agentToken(pc.agentId), null)
        settings.update { s -> s.copy(pcs = s.pcs.filterNot { it.agentId == pc.agentId }, activePcId = if (s.activePcId == pc.agentId) null else s.activePcId) }
        connect()
    }

    suspend fun setActive(pc: PairedPc) { settings.update { it.copy(activePcId = pc.agentId) }; connect() }

    fun run(action: ActionDefinition, onResult: (ActionResult) -> Unit = {}) = scope.launch { onResult(engine.execute(action)) }
}
