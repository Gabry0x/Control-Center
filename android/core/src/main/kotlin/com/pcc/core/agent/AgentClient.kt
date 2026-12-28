package com.pcc.core.agent

import com.pcc.core.engine.RemoteExecutor
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.ActionJson
import com.pcc.core.model.ActionResult
import com.pcc.core.model.ActionSource
import com.pcc.core.model.ActionTypeDescriptor
import com.pcc.core.model.ParameterSpec
import com.pcc.core.net.HttpException
import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpTransport
import kotlinx.serialization.KSerializer
import kotlinx.serialization.Serializable
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.builtins.MapSerializer
import kotlinx.serialization.builtins.serializer
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put

/**
 * A PC the phone is paired with. The token is kept in secure storage, never in this record.
 * [remoteHost] is the PC's Tailscale address, used when [host] (home network) cannot be reached: "access from outside
 * home". The same pinned certificate and token are used on both routes.
 */
@Serializable
data class PairedPc(
    val agentId: String,
    val name: String,
    val host: String,
    val port: Int = 5287,
    val certificateSha256: String? = null,
    val remoteHost: String? = null,
) {
    /** Addresses to try, home network first: on Wi-Fi at home it is the shortest path, and it works without Tailscale. */
    fun routes(): List<String> = listOfNotNull(host, remoteHost?.takeIf { it.isNotBlank() }).distinct()

    /** True when [address] is the outside-home (Tailscale) route of this PC. */
    fun isAway(address: String): Boolean = remoteHost != null && address == remoteHost && address != host
}

/** Where to reach a PC now; [newHost] is its home address when it turned out to have changed. */
data class Route(val address: String, val newHost: String? = null)

/**
 * The home address when it answers. Else [find] looks for the same PC on this network (its router may have given it
 * a new address after a restart), and only then the away address. A new address is believed only if it answers with
 * the pinned certificate ([reachable]), so without a pinned certificate nothing is searched.
 */
suspend fun chooseRoute(pc: PairedPc, reachable: suspend (String) -> Boolean, find: suspend () -> String?): Route {
    if (reachable(pc.host)) return Route(pc.host)
    val found = if (pc.certificateSha256 == null) null else find()
    if (!found.isNullOrBlank() && found != pc.host && found != pc.remoteHost && reachable(found)) return Route(found, newHost = found)
    val away = pc.remoteHost?.takeIf { it.isNotBlank() && it != pc.host && reachable(it) }
    return Route(away ?: pc.host)
}

/** "Access from outside home" on the PC (GET/PUT /api/v1/remote-access). */
@Serializable
data class RemoteAccessStatus(val enabled: Boolean = false, val tailscaleAddress: String? = null, val tailscaleConnected: Boolean = false)

/**
 * The away address to remember for [pc] after reading the PC's [status]: the Tailscale address while the switch is on,
 * the saved one otherwise (a PC that is briefly disconnected from Tailscale keeps its address), null when turned off.
 */
fun rememberedRemoteHost(pc: PairedPc, status: RemoteAccessStatus): String? = when {
    !status.enabled -> null
    !status.tailscaleAddress.isNullOrBlank() -> status.tailscaleAddress
    else -> pc.remoteHost
}

@Serializable
data class AgentInfo(val name: String, val agentId: String, val apiVersion: String, val version: String, val platform: String, val certificateSha256: String? = null)

/** On the Linux server: whether the main PC is on, and the action types only it can run (GET /api/v1/main-pc). */
@Serializable
data class MainPcStatus(val online: Boolean = true, val actions: List<String> = emptyList())

/** Updates downloaded by the agent from the GitHub releases (GET /api/v1/update). */
@Serializable
data class UpdateStatus(
    val currentVersion: String = "", val latestVersion: String? = null, val releaseUrl: String? = null, val releaseNotes: String? = null,
    val agentUpdateReady: Boolean = false, val apkVersion: String? = null, val apkSize: Long? = null,
    val lastCheck: String? = null, val lastError: String? = null, val checking: Boolean = false,
)

/** Semantic versions "MAJOR.MINOR.PATCH[-pre]": true when [candidate] is newer than [current]. Unparseable → false. */
fun isNewerVersion(candidate: String?, current: String?): Boolean {
    fun parse(v: String?): Pair<List<Int>, String?>? {
        val m = Regex("""^v?(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?(?:\+.*)?$""").matchEntire(v?.trim() ?: return null) ?: return null
        return listOf(m.groupValues[1].toInt(), m.groupValues[2].toInt(), m.groupValues[3].toInt()) to m.groupValues[4].ifEmpty { null }
    }
    val (a, preA) = parse(candidate) ?: return false
    val (b, preB) = parse(current) ?: return false
    for (i in 0..2) if (a[i] != b[i]) return a[i] > b[i]
    return when {
        preA == preB -> false
        preA == null -> true // 2.5.0 > 2.5.0-beta
        preB == null -> false
        else -> preA > preB
    }
}

@Serializable
data class PluginDependency(val id: String, val version: String? = null)

@Serializable
data class PluginCompatibility(val agentApi: String = "", val platforms: List<String> = emptyList())

@Serializable
data class PluginManifest(
    val id: String, val name: String, val description: String = "", val version: String, val author: String, val icon: String = "extension",
    val permissions: List<String> = emptyList(), val dependencies: List<PluginDependency> = emptyList(), val capabilities: List<String> = emptyList(),
    val compatibility: PluginCompatibility = PluginCompatibility(), val configuration: List<ParameterSpec> = emptyList(),
)

@Serializable
data class PluginInfo(
    val manifest: PluginManifest, val status: String, val statusMessage: String = "", val enabled: Boolean = false, val builtIn: Boolean = false,
    val grantedPermissions: List<String> = emptyList(), val pendingPermissions: List<String> = emptyList(), val dependents: List<String> = emptyList(),
    val configuration: JsonObject = JsonObject(emptyMap()),
)

@Serializable
data class AuditEntry(val timestamp: String, val correlationId: String = "", val source: String, val actionType: String, val actionName: String? = null,
    val status: String, val message: String = "", val depth: Int = 0, val pluginId: String? = null)

@Serializable
data class SecurityOptions(
    val aiEnabled: Boolean = true, val aiReadOnly: Boolean = false, val aiAllowedCategories: List<String> = emptyList(),
    val aiBlockedActionTypes: List<String> = emptyList(), val confirmSensitiveUserActions: Boolean = false,
)

@Serializable
private data class PairResponse(val token: String, val deviceId: String, val agent: AgentInfo)

@Serializable
private data class ExecuteBody(val action: ActionDefinition, val source: ActionSource, val confirmationToken: String? = null)

/** REST client for the Windows agent (shared/Protocol/api.md). TLS pinning is done by the transport. */
class AgentClient(private val http: HttpTransport, private val baseUrl: String, private val token: () -> String?) : RemoteExecutor {
    private val json = ActionJson.json

    private suspend fun <T> call(method: String, path: String, serializer: KSerializer<T>, body: String? = null, auth: Boolean = true, timeoutMs: Long = 30_000): T {
        val headers = buildMap {
            put("Accept", "application/json")
            if (body != null) put("Content-Type", "application/json")
            if (auth) token()?.let { put("Authorization", "Bearer $it") }
        }
        val res = http.send(HttpRequest(method, baseUrl.trimEnd('/') + "/api/v1" + path, headers, body, timeoutMs))
        if (!res.isSuccess) {
            val msg = runCatching { json.parseToJsonElement(res.body).jsonObject["error"]?.jsonPrimitive?.content }.getOrNull()
            throw HttpException(res.status, msg ?: if (res.status == 401) "Not paired or access revoked" else "Agent error ${res.status}")
        }
        return json.decodeFromString(serializer, res.body)
    }

    suspend fun info(): AgentInfo = call("GET", "/info", AgentInfo.serializer(), auth = false)

    /** Returns (token, agent). The caller stores the token in secure storage. */
    suspend fun pair(code: String, deviceName: String): Pair<String, AgentInfo> {
        val body = buildJsonObject { put("code", code); put("deviceName", deviceName) }.toString()
        val r = call("POST", "/pair", PairResponse.serializer(), body, auth = false)
        return r.token to r.agent
    }

    override suspend fun descriptors(): List<ActionTypeDescriptor> = call("GET", "/actions/types", ListSerializer(ActionTypeDescriptor.serializer()))

    override suspend fun execute(action: ActionDefinition, source: ActionSource, confirmationToken: String?): ActionResult {
        val agentSource = if (source == ActionSource.AI) ActionSource.AI else ActionSource.USER
        val body = json.encodeToString(ExecuteBody.serializer(), ExecuteBody(action, agentSource, confirmationToken))
        // A model on the PC reading several emails takes minutes.
        val wait = if (action.type == com.pcc.core.home.MailSummary.ACTION) 900_000L else 90_000L
        return call("POST", "/actions/execute", ActionResult.serializer(), body, timeoutMs = wait)
    }

    suspend fun plugins(): List<PluginInfo> = call("GET", "/plugins", ListSerializer(PluginInfo.serializer()))
    suspend fun setPluginEnabled(id: String, enabled: Boolean): PluginInfo = call("POST", "/plugins/$id/${if (enabled) "enable" else "disable"}", PluginInfo.serializer(), "{}")
    suspend fun changePermissions(id: String, grant: List<String>, revoke: List<String>): PluginInfo =
        call("POST", "/plugins/$id/permissions", PluginInfo.serializer(), buildJsonObject {
            put("grant", kotlinx.serialization.json.JsonArray(grant.map { kotlinx.serialization.json.JsonPrimitive(it) }))
            put("revoke", kotlinx.serialization.json.JsonArray(revoke.map { kotlinx.serialization.json.JsonPrimitive(it) }))
        }.toString())
    suspend fun configurePlugin(id: String, config: JsonObject): PluginInfo = call("PUT", "/plugins/$id/config", PluginInfo.serializer(), config.toString())
    suspend fun importPlugin(packageJson: String): PluginInfo = call("POST", "/plugins/import", PluginInfo.serializer(), packageJson)
    suspend fun removePlugin(id: String): JsonElement = call("DELETE", "/plugins/$id", JsonElement.serializer())
    suspend fun permissionDescriptions(): Map<String, String> = call("GET", "/permissions", MapSerializer(String.serializer(), String.serializer()))
    suspend fun audit(limit: Int = 100): List<AuditEntry> = call("GET", "/audit?limit=$limit", ListSerializer(AuditEntry.serializer()))
    suspend fun mainPc(): MainPcStatus = call("GET", "/main-pc", MainPcStatus.serializer(), timeoutMs = 10_000)

    suspend fun remoteAccess(): RemoteAccessStatus = call("GET", "/remote-access", RemoteAccessStatus.serializer(), timeoutMs = 10_000)
    suspend fun setRemoteAccess(enabled: Boolean): RemoteAccessStatus =
        call("PUT", "/remote-access", RemoteAccessStatus.serializer(), buildJsonObject { put("enabled", enabled) }.toString(), timeoutMs = 10_000)
    // ---- Notifications on the phone (Firebase project of the user, encrypted per phone) ----
    suspend fun pushStatus(): com.pcc.core.push.PushStatus = call("GET", "/push/status", com.pcc.core.push.PushStatus.serializer(), timeoutMs = 10_000)
    suspend fun setPushFirebase(serviceAccount: String, googleServices: String): com.pcc.core.push.PushStatus =
        call("PUT", "/push/firebase", com.pcc.core.push.PushStatus.serializer(),
            buildJsonObject { put("serviceAccount", serviceAccount); put("googleServices", googleServices) }.toString())
    suspend fun clearPushFirebase(): com.pcc.core.push.PushStatus = call("DELETE", "/push/firebase", com.pcc.core.push.PushStatus.serializer())
    suspend fun registerPush(token: String, key: String): com.pcc.core.push.PushStatus =
        call("PUT", "/push/device", com.pcc.core.push.PushStatus.serializer(), buildJsonObject { put("token", token); put("key", key) }.toString(), timeoutMs = 10_000)
    suspend fun unregisterPush(): com.pcc.core.push.PushStatus = call("DELETE", "/push/device", com.pcc.core.push.PushStatus.serializer())
    suspend fun setPushOptions(o: com.pcc.core.push.PushOptions): com.pcc.core.push.PushStatus =
        call("PUT", "/push/options", com.pcc.core.push.PushStatus.serializer(), json.encodeToString(com.pcc.core.push.PushOptions.serializer(), o))
    suspend fun testPush(): com.pcc.core.push.PushStatus = call("POST", "/push/test", com.pcc.core.push.PushStatus.serializer(), "{}", timeoutMs = 30_000)
    /** One email of the Home's Posta widget (read-only). */
    suspend fun googleMail(id: String): com.pcc.core.home.MailDetail =
        call("GET", "/google/mail/${java.net.URLEncoder.encode(id, "UTF-8")}", com.pcc.core.home.MailDetail.serializer(), timeoutMs = 30_000)

    /** Appointments and latest emails for the Home (read-only). */
    suspend fun googleOverview(): com.pcc.core.home.GoogleOverview = call("GET", "/google/overview", com.pcc.core.home.GoogleOverview.serializer(), timeoutMs = 30_000)
    /** Aurora's notes and their links, without their text. */
    suspend fun memoryGraph(): com.pcc.core.home.NoteGraph = call("GET", "/memory/graph", com.pcc.core.home.NoteGraph.serializer(), timeoutMs = 20_000)
    suspend fun reminders(): List<com.pcc.core.push.ReminderItem> = call("GET", "/push/reminders", ListSerializer(com.pcc.core.push.ReminderItem.serializer()))
    suspend fun cancelReminder(id: String): JsonElement = call("DELETE", "/push/reminders/${java.net.URLEncoder.encode(id, "UTF-8")}", JsonElement.serializer())

    suspend fun security(): SecurityOptions = call("GET", "/security", SecurityOptions.serializer())
    suspend fun updateSecurity(o: SecurityOptions): SecurityOptions = call("PUT", "/security", SecurityOptions.serializer(), json.encodeToString(SecurityOptions.serializer(), o))

    // ---- Smart home (device and account management; control goes through the smarthome.* actions) ----
    suspend fun smartDevices(withState: Boolean = false): List<com.pcc.core.smarthome.SmartDevice> =
        call("GET", "/smarthome/devices?state=$withState", ListSerializer(com.pcc.core.smarthome.SmartDevice.serializer()), timeoutMs = 20_000)
    suspend fun saveSmartDevice(input: com.pcc.core.smarthome.SmartDeviceInput): com.pcc.core.smarthome.SmartDevice =
        call("PUT", "/smarthome/devices", com.pcc.core.smarthome.SmartDevice.serializer(), json.encodeToString(com.pcc.core.smarthome.SmartDeviceInput.serializer(), input))
    suspend fun removeSmartDevice(id: String): JsonElement = call("DELETE", "/smarthome/devices/${java.net.URLEncoder.encode(id, "UTF-8")}", JsonElement.serializer())
    /** Searches the LAN for all supported brands (takes about 7 seconds). */
    suspend fun discoverSmartDevices(): List<com.pcc.core.smarthome.DiscoveredSmartDevice> =
        call("POST", "/smarthome/discover", ListSerializer(com.pcc.core.smarthome.DiscoveredSmartDevice.serializer()), "{}", timeoutMs = 30_000)
    suspend fun smartAccounts(): com.pcc.core.smarthome.SmartAccounts = call("GET", "/smarthome/accounts", com.pcc.core.smarthome.SmartAccounts.serializer())
    suspend fun setTapoAccount(email: String, password: String): com.pcc.core.smarthome.SmartAccounts =
        call("PUT", "/smarthome/accounts/tapo", com.pcc.core.smarthome.SmartAccounts.serializer(), buildJsonObject { put("email", email); put("password", password) }.toString())
    suspend fun setTuyaCloud(accessId: String, accessSecret: String, region: String): com.pcc.core.smarthome.SmartAccounts =
        call("PUT", "/smarthome/accounts/tuya", com.pcc.core.smarthome.SmartAccounts.serializer(),
            buildJsonObject { put("accessId", accessId); put("accessSecret", accessSecret); put("region", region) }.toString())
    suspend fun clearSmartAccount(provider: String): com.pcc.core.smarthome.SmartAccounts =
        call("DELETE", "/smarthome/accounts/$provider", com.pcc.core.smarthome.SmartAccounts.serializer())
    /** Reads every linked account, searches the LAN and adds/updates devices on the PC. */
    suspend fun syncSmartHome(): com.pcc.core.smarthome.SmartSyncResult =
        call("POST", "/smarthome/sync", com.pcc.core.smarthome.SmartSyncResult.serializer(), "{}", timeoutMs = 120_000)
    suspend fun startSmartLifeLogin(userCode: String, showOnPc: Boolean = true): com.pcc.core.smarthome.SmartLifeQr =
        call("POST", "/smarthome/accounts/smartlife/qr", com.pcc.core.smarthome.SmartLifeQr.serializer(),
            buildJsonObject { put("userCode", userCode); put("showOnPc", showOnPc) }.toString(), timeoutMs = 30_000)
    suspend fun pollSmartLifeLogin(): com.pcc.core.smarthome.SmartLifePoll =
        call("POST", "/smarthome/accounts/smartlife/poll", com.pcc.core.smarthome.SmartLifePoll.serializer(), "{}", timeoutMs = 30_000)
    /** Shows the phone's own Smart Life login QR on the PC screen (agent 3.0.2+); also returns it as a PNG. */
    suspend fun showPhoneSmartLifeQr(qr: String): com.pcc.core.smarthome.SmartLifeQr =
        call("POST", "/smarthome/accounts/smartlife/show-phone-qr", com.pcc.core.smarthome.SmartLifeQr.serializer(),
            buildJsonObject { put("qr", qr) }.toString(), timeoutMs = 15_000)
    suspend fun hidePhoneSmartLifeQr() { call("POST", "/smarthome/accounts/smartlife/hide-phone-qr", JsonElement.serializer(), "{}", timeoutMs = 10_000) }

    // ---- Diagnostics ------------------------------------------------------------------------
    /** Measured RAM/CPU of the Windows agent: {"process": {"agent": {...}, "children": [...], "otherInstances": [...]}}. */
    suspend fun diagnostics(): JsonElement = call("GET", "/diagnostics", JsonElement.serializer(), null, timeoutMs = 15_000)

    // ---- JARVIS (assistant running on the PC, AI through the Gemini API) ----------------------
    private suspend fun jarvis(method: String, path: String, body: JsonObject? = null, timeoutMs: Long = 30_000): JsonElement =
        call(method, "/jarvis$path", JsonElement.serializer(), body?.toString() ?: if (method == "GET" || method == "DELETE") null else "{}", timeoutMs = timeoutMs)

    private val LESSON_PATH = Regex("(/[A-Za-z0-9-]{1,40}){0,2}")

    /** The lessons of the PC (/lessons…); the screen that shows them reads the JSON itself. [path] is "" or "/id/…". */
    suspend fun lessons(method: String, path: String, body: String? = null, timeoutMs: Long = 60_000): JsonElement {
        require(method in setOf("GET", "POST", "DELETE") && LESSON_PATH.matches(path)) { "Richiesta non valida" }
        return try {
            call(method, "/lessons$path", JsonElement.serializer(), body, timeoutMs = timeoutMs)
        } catch (e: HttpException) {
            // A 404 with no message of its own: this agent has no lessons at all, it is older than 4.7.0.
            if (e.status == 404 && e.message == "Agent error 404") throw HttpException(404, OLD_AGENT_NO_LESSONS)
            throw e
        }
    }

    suspend fun jarvisState(): JsonElement = jarvis("GET", "/state")
    /** A typed or dictated request. Long timeout: the AI may chain several tools. */
    /** [place]: where the phone is (see Weather.auroraPlace), for the weather of the day's briefing. */
    suspend fun jarvisAsk(text: String, rid: String? = null, place: JsonObject? = null, followUp: Boolean = false): JsonElement =
        jarvis("POST", "/ask", buildJsonObject { put("text", text); if (rid != null) put("rid", rid); if (place != null) put("place", place); if (followUp) put("followUp", true) }, timeoutMs = 960_000)
    suspend fun jarvisStop(): JsonElement = jarvis("POST", "/stop")
    suspend fun jarvisClear(): JsonElement = jarvis("POST", "/clear")
    suspend fun jarvisClearMemory(): JsonElement = jarvis("DELETE", "/memory")
    suspend fun jarvisConfirm(id: String, approve: Boolean): JsonElement = jarvis("POST", "/confirm/$id", buildJsonObject { put("approve", approve) })
    /** A spoken answer to a question: the PC decides if it is a yes, a no or something else ("other"). */
    suspend fun jarvisSay(id: String, text: String): JsonElement = jarvis("POST", "/confirm/$id/say", buildJsonObject { put("text", text) })
    /** The user's own phrases ("buonanotte Aurora" → spegni il PC), kept on the PC. */
    suspend fun auroraPhrases(): com.pcc.core.jarvis.AuroraPhraseList = call("GET", "/jarvis/phrases", com.pcc.core.jarvis.AuroraPhraseList.serializer())
    suspend fun setAuroraPhrases(list: List<com.pcc.core.jarvis.AuroraPhrase>): com.pcc.core.jarvis.AuroraPhraseList =
        call("PUT", "/jarvis/phrases", com.pcc.core.jarvis.AuroraPhraseList.serializer(),
            json.encodeToString(com.pcc.core.jarvis.AuroraPhraseUpdate.serializer(), com.pcc.core.jarvis.AuroraPhraseUpdate(list)))
    suspend fun jarvisSettings(): JsonElement = jarvis("GET", "/settings")
    suspend fun jarvisUpdateSettings(changes: JsonObject): JsonElement = jarvis("PUT", "/settings", changes)
    suspend fun jarvisTest(): JsonElement = jarvis("POST", "/test", timeoutMs = 20_000)
    /** Models of the main AI endpoint, or of the backup ([backup] true): for the model pickers. */
    /** Aurora's Microsoft neural voice: {ok, audio (MP3, base64)} or {ok:false, error}, read on the PC by edge-tts. */
    suspend fun jarvisTts(text: String, voice: String, rate: String, pitch: String): JsonElement =
        jarvis("POST", "/tts", buildJsonObject { put("text", text); put("voice", voice); put("rate", rate); put("pitch", pitch) }, timeoutMs = 25_000)
    suspend fun jarvisModels(backup: Boolean = false): JsonElement = jarvis("GET", if (backup) "/models?endpoint=backup" else "/models", timeoutMs = 20_000)
    /** Models of the user's ChatGPT account (they follow the plan: Go, Free…). */
    suspend fun chatGptModels(): JsonElement = jarvis("GET", "/models?endpoint=chatgpt", timeoutMs = 20_000)

    // ---- ChatGPT (the user's plan) as Aurora's first model ----------------------------------
    /** Signed in, e-mail, plan, pause (limit reached) — never a token. */
    suspend fun chatGptStatus(): JsonElement = jarvis("GET", "/chatgpt")
    /** Opens OpenAI's login page in the PC's browser: the password is typed only there. */
    suspend fun chatGptLogin(): JsonElement = jarvis("POST", "/chatgpt/login")
    suspend fun chatGptLogout(): JsonElement = jarvis("POST", "/chatgpt/logout")

    // ---- Spotify account for Aurora (Web API, the user's own developer app) ----------------
    suspend fun spotifyStatus(): JsonElement = call("GET", "/spotify/status", JsonElement.serializer())
    suspend fun spotifySetClientId(clientId: String): JsonElement =
        call("PUT", "/spotify/settings", JsonElement.serializer(), buildJsonObject { put("clientId", clientId) }.toString())
    /** Opens the Spotify login in the PC's browser. */
    suspend fun spotifyConnect(): JsonElement = call("POST", "/spotify/connect", JsonElement.serializer(), "{}")
    suspend fun spotifyDisconnect(): JsonElement = call("POST", "/spotify/disconnect", JsonElement.serializer(), "{}")

    // ---- Google account for Aurora (Gmail, Calendar: the user's own OAuth client) --------
    suspend fun googleStatus(): JsonElement = call("GET", "/google/status", JsonElement.serializer())
    /** Client ID and secret of the user's "Desktop app" OAuth client; a blank secret keeps the saved one. */
    /** [access]: "read" (only read) or "full" (also write and send, always with confirmation); used at the next login. */
    suspend fun googleSetClient(clientId: String, clientSecret: String?, access: String? = null): JsonElement =
        call("PUT", "/google/settings", JsonElement.serializer(), buildJsonObject {
            put("clientId", clientId)
            if (!clientSecret.isNullOrBlank()) put("clientSecret", clientSecret)
            if (access != null) put("access", access)
        }.toString())
    /** Opens Google's consent page in the PC's browser. */
    suspend fun googleConnect(): JsonElement = call("POST", "/google/connect", JsonElement.serializer(), "{}")
    suspend fun googleDisconnect(): JsonElement = call("POST", "/google/disconnect", JsonElement.serializer(), "{}")

    // ---- Updates ----------------------------------------------------------------------------
    suspend fun updateStatus(): UpdateStatus = call("GET", "/update", UpdateStatus.serializer(), timeoutMs = 10_000)
    /** Asks the agent to check GitHub now (downloads included, so it can take a while). */
    suspend fun checkUpdates(): UpdateStatus = call("POST", "/update/check", UpdateStatus.serializer(), "{}", timeoutMs = 600_000)
    /** Starts the agent installer on the PC: Windows asks for administrator rights there. */
    suspend fun installAgentUpdate(): JsonElement = call("POST", "/update/agent/install", JsonElement.serializer(), "{}")
    // ---- New device: pairing QR from a paired device, settings copied through the PC ----------
    /** Pairing link (same as the PC's QR code) for another phone or tablet. */
    suspend fun pairInvite(): com.pcc.core.transfer.PairInvite =
        call("POST", "/pair/invite", com.pcc.core.transfer.PairInvite.serializer(), "{}", timeoutMs = 10_000)
    /** Leaves this device's settings on the PC (encrypted there) for a device paired later. */
    suspend fun uploadProfile(profile: com.pcc.core.transfer.DeviceProfile): JsonElement =
        call("PUT", "/profile", JsonElement.serializer(), json.encodeToString(com.pcc.core.transfer.DeviceProfile.serializer(), profile), timeoutMs = 20_000)
    /** The most recent settings left by another device, or null when there are none (or the agent is older). */
    suspend fun latestProfile(): com.pcc.core.transfer.SharedProfile? = try {
        call("GET", "/profile/latest", com.pcc.core.transfer.SharedProfile.serializer(), timeoutMs = 20_000)
    } catch (e: HttpException) {
        if (e.status == 404 || e.status == 405) null else throw e
    }

    // ---- Macros made in the app, copied to the PC (Aurora and the command center run them there) ----
    /** Replaces the PC's copy of the macros. False when the agent is older and has no place for them. */
    suspend fun uploadMacros(macros: List<com.pcc.core.model.Macro>): Boolean = try {
        call("PUT", "/macros", JsonElement.serializer(), com.pcc.core.macros.MacroSync.payload(macros).toString(), timeoutMs = 20_000)
        true
    } catch (e: HttpException) {
        if (e.status == 404 || e.status == 405) false else throw e
    }

    // ---- Command center (Aurora OS): the PC plans, checks and runs; the app shows ----
    /** The PC's command center over this connection. */
    val commands: com.pcc.core.commands.CommandApi get() = object : com.pcc.core.commands.CommandApi {
        override suspend fun plan(text: String) =
            call("POST", "/commands/plan", com.pcc.core.commands.CommandPlan.serializer(), buildJsonObject { put("text", text) }.toString(), timeoutMs = 40_000)
        override suspend fun run(planId: String, confirmationToken: String?) =
            call("POST", "/commands/run", com.pcc.core.commands.CommandRun.serializer(),
                buildJsonObject { put("planId", planId); confirmationToken?.let { put("confirmationToken", it) } }.toString(), timeoutMs = 120_000)
        override suspend fun history(limit: Int) =
            call("GET", "/commands/history?limit=$limit", ListSerializer(com.pcc.core.commands.CommandRun.serializer()), timeoutMs = 10_000)
        override suspend fun suggest(text: String, max: Int) =
            call("GET", "/commands/suggest?q=${java.net.URLEncoder.encode(text, "UTF-8")}&max=$max", ListSerializer(com.pcc.core.commands.CommandSuggestion.serializer()), timeoutMs = 10_000)
    }

    /** The PC's ambienti (Aurora OS workspaces) and monitors. */
    val ambienti: com.pcc.core.commands.AmbientiApi get() = object : com.pcc.core.commands.AmbientiApi {
        override suspend fun list() = call("GET", "/workspaces", ListSerializer(com.pcc.core.commands.Ambiente.serializer()), timeoutMs = 10_000)
        override suspend fun save(a: com.pcc.core.commands.Ambiente) =
            call("PUT", "/workspaces", com.pcc.core.commands.Ambiente.serializer(), json.encodeToString(com.pcc.core.commands.Ambiente.serializer(), a), timeoutMs = 15_000)
        override suspend fun delete(id: String) { call("DELETE", "/workspaces/${java.net.URLEncoder.encode(id, "UTF-8")}", JsonElement.serializer(), timeoutMs = 10_000) }
        override suspend fun displays() = call("GET", "/displays", ListSerializer(com.pcc.core.commands.DisplayInfo.serializer()), timeoutMs = 10_000)
        override suspend fun execute(action: ActionDefinition, confirmationToken: String?) = this@AgentClient.execute(action, ActionSource.USER, confirmationToken)
    }

    /** File search in the folders authorised on the PC. */
    val files: com.pcc.core.commands.FilesApi get() = object : com.pcc.core.commands.FilesApi {
        private val folders = com.pcc.core.commands.SearchFolders.serializer()
        private fun enc(s: String) = java.net.URLEncoder.encode(s, "UTF-8")
        override suspend fun search(query: String, kind: String?, days: Int?) = call("GET",
            "/files/search?q=${enc(query)}" + (kind?.let { "&kind=${enc(it)}" } ?: "") + (days?.let { "&days=$it" } ?: ""),
            ListSerializer(com.pcc.core.commands.FoundFile.serializer()), timeoutMs = 15_000)
        override suspend fun folders() = call("GET", "/files/folders", folders, timeoutMs = 10_000)
        override suspend fun addFolder(path: String) = call("POST", "/files/folders", folders,
            json.encodeToString(JsonObject.serializer(), buildJsonObject { put("path", path) }), timeoutMs = 15_000)
        override suspend fun removeFolder(id: String) = call("DELETE", "/files/folders/${enc(id)}", folders, timeoutMs = 10_000)
        override suspend fun setOptions(options: com.pcc.core.commands.FileSearchOptions) = call("PUT", "/files/options", folders,
            json.encodeToString(com.pcc.core.commands.FileSearchOptions.serializer(), options), timeoutMs = 10_000)
        override suspend fun reindex() = call("POST", "/files/reindex", folders, "{}", timeoutMs = 10_000)
        override suspend fun browse(path: String?) = call("GET", "/files/browse" + (path?.let { "?path=${enc(it)}" } ?: ""),
            com.pcc.core.commands.BrowseResult.serializer(), timeoutMs = 10_000)
        override suspend fun clearIndex() {
            call("DELETE", "/storage/file-index", JsonElement.serializer(), timeoutMs = 15_000)
            // The Memoria's vectors for search by meaning go too (missing when the PC has no embedding model wired).
            runCatching { call("DELETE", "/storage/memory-vectors", JsonElement.serializer(), timeoutMs = 15_000) }
        }
        override suspend fun execute(action: ActionDefinition, confirmationToken: String?) = this@AgentClient.execute(action, ActionSource.USER, confirmationToken)
        override suspend fun meaning() = call("GET", "/files/meaning", com.pcc.core.commands.MeaningInfo.serializer(), timeoutMs = 10_000)
        override suspend fun pullMeaningModel(images: Boolean) = call("POST", "/files/meaning/pull" + (if (images) "?which=images" else ""),
            com.pcc.core.commands.MeaningInfo.serializer(), "{}", timeoutMs = 15_000)
        override suspend fun similar(id: Long, kind: String?) = call("GET", "/files/$id/similar" + (kind?.let { "?kind=${enc(it)}" } ?: ""),
            ListSerializer(com.pcc.core.commands.FoundFile.serializer()), timeoutMs = 15_000)
        override suspend fun thumbnail(id: Long): ByteArray? {
            val r = call("GET", "/files/$id/thumbnail", JsonObject.serializer(), timeoutMs = 15_000)
            return r["jpeg"]?.jsonPrimitive?.content?.let { java.util.Base64.getDecoder().decode(it) }
        }
    }

    /** Documents on the PC: the local model (Ollama or Strata) and the actions documents.* (results come back only to the app). */
    val documents: com.pcc.core.commands.DocumentsApi get() = object : com.pcc.core.commands.DocumentsApi {
        private val info = com.pcc.core.commands.LocalModelInfo.serializer()
        override suspend fun model() = call("GET", "/documents/model", info, timeoutMs = 10_000)
        override suspend fun setModel(name: String) = call("PUT", "/documents/model", info,
            json.encodeToString(JsonObject.serializer(), buildJsonObject { put("localModel", name) }), timeoutMs = 10_000)
        override suspend fun pull() = call("POST", "/documents/model/pull", info, "{}", timeoutMs = 15_000)
        override suspend fun installOllama() { call("POST", "/documents/model/install", JsonElement.serializer(), "{}", timeoutMs = 10_000) }
        override suspend fun uploads() = call("GET", "/documents/uploads", ListSerializer(com.pcc.core.commands.FoundFile.serializer()), timeoutMs = 10_000)
        /** A large photo from outside home takes a while. */
        override suspend fun upload(name: String, base64: String, place: String) = call("POST", "/documents/upload", com.pcc.core.commands.FoundFile.serializer(),
            json.encodeToString(JsonObject.serializer(), buildJsonObject { put("name", name); put("file", base64); put("place", place) }), timeoutMs = 300_000)
        /** A long document on a small local model can take minutes: wait longer than for other actions. */
        override suspend fun execute(action: ActionDefinition, confirmationToken: String?) = call("POST", "/actions/execute", ActionResult.serializer(),
            json.encodeToString(ExecuteBody.serializer(), ExecuteBody(action, ActionSource.USER, confirmationToken)), timeoutMs = 900_000)
    }

    /** Aurora's memory (Memoria): notes in the memory folder on the PC. */
    val memory: com.pcc.core.commands.MemoryApi get() = object : com.pcc.core.commands.MemoryApi {
        private fun enc(s: String) = java.net.URLEncoder.encode(s, "UTF-8")
        private val note = com.pcc.core.commands.MemoryNote.serializer()
        override suspend fun list(query: String?, area: String?, review: Boolean) = call("GET",
            "/memory/notes?" + listOfNotNull(query?.let { "q=${enc(it)}" }, area?.let { "area=${enc(it)}" }, if (review) "filter=review" else null).joinToString("&"),
            com.pcc.core.commands.MemoryList.serializer(), timeoutMs = 15_000)
        override suspend fun note(id: String) = call("GET", "/memory/note?id=${enc(id)}", note, timeoutMs = 10_000)
        override suspend fun save(edit: com.pcc.core.commands.NoteEdit) = call("PUT", "/memory/note", note,
            json.encodeToString(com.pcc.core.commands.NoteEdit.serializer(), edit), timeoutMs = 15_000)
        override suspend fun delete(id: String) { call("DELETE", "/memory/note?id=${enc(id)}", JsonElement.serializer(), timeoutMs = 10_000) }
        override suspend fun confirm(id: String) = call("POST", "/memory/note/confirm?id=${enc(id)}", note, "{}", timeoutMs = 10_000)
        override suspend fun sync() = call("POST", "/memory/sync", com.pcc.core.commands.MemoryStatus.serializer(), "{}", timeoutMs = 30_000)
    }

    /** Study and work plans on the PC (Aurora OS tab → Progetti, and the cards in the chat). */
    val plans: com.pcc.core.commands.PlansApi get() = object : com.pcc.core.commands.PlansApi {
        private val out = com.pcc.core.commands.PlanOutcome.serializer()
        override suspend fun overview() = call("GET", "/plans", com.pcc.core.commands.PlansOverview.serializer(), timeoutMs = 20_000)
        override suspend fun confirm(id: String?) = call("POST", "/plans/confirm", out,
            json.encodeToString(JsonObject.serializer(), buildJsonObject { id?.let { put("id", JsonPrimitive(it)) } }), timeoutMs = 90_000)
        override suspend fun cancel() = call("POST", "/plans/cancel", out, "{}", timeoutMs = 15_000)
        override suspend fun change(request: com.pcc.core.commands.PlanChangeRequest) = call("POST", "/plans/change", out,
            json.encodeToString(com.pcc.core.commands.PlanChangeRequest.serializer(), request), timeoutMs = 30_000)
        override suspend fun start(block: String?, project: String?) = call("POST", "/plans/start", out,
            json.encodeToString(JsonObject.serializer(), buildJsonObject {
                block?.let { put("block", JsonPrimitive(it)) }
                project?.let { put("project", JsonPrimitive(it)) }
            }), timeoutMs = 30_000)
        override suspend fun stop() = call("POST", "/plans/stop", out, "{}", timeoutMs = 30_000)
        override suspend fun restore() = call("POST", "/plans/restore", out, "{}", timeoutMs = 30_000)
    }

    /** Projects and tasks in Aurora's memory folder on the PC (the user's own changes). */
    val projects: com.pcc.core.commands.ProjectsApi get() = object : com.pcc.core.commands.ProjectsApi {
        private fun enc(s: String) = java.net.URLEncoder.encode(s, "UTF-8")
        private val project = com.pcc.core.commands.ProjectInfo.serializer()
        override suspend fun overview() = call("GET", "/projects", com.pcc.core.commands.ProjectsOverview.serializer(), timeoutMs = 15_000)
        override suspend fun create(name: String, description: String?, deadline: String?) = call("POST", "/projects", project,
            json.encodeToString(com.pcc.core.commands.ProjectPatch.serializer(), com.pcc.core.commands.ProjectPatch(name = name, description = description, deadline = deadline)), timeoutMs = 15_000)
        override suspend fun update(id: String, patch: com.pcc.core.commands.ProjectPatch) = call("PUT", "/projects/${enc(id)}", project,
            json.encodeToString(com.pcc.core.commands.ProjectPatch.serializer(), patch), timeoutMs = 15_000)
        override suspend fun delete(id: String) { call("DELETE", "/projects/${enc(id)}", JsonElement.serializer(), timeoutMs = 15_000) }
        override suspend fun addTasks(id: String, tasks: List<com.pcc.core.commands.NewTask>) = call("POST", "/projects/${enc(id)}/tasks", project,
            json.encodeToString(JsonObject.serializer(), buildJsonObject { put("tasks", json.encodeToJsonElement(ListSerializer(com.pcc.core.commands.NewTask.serializer()), tasks)) }), timeoutMs = 15_000)
        override suspend fun updateTask(id: String, taskId: String, patch: com.pcc.core.commands.TaskPatch) = call("PUT", "/projects/${enc(id)}/tasks/${enc(taskId)}", project,
            json.encodeToString(com.pcc.core.commands.TaskPatch.serializer(), patch), timeoutMs = 15_000)
        override suspend fun deleteTask(id: String, taskId: String) = call("DELETE", "/projects/${enc(id)}/tasks/${enc(taskId)}", project, timeoutMs = 15_000)
    }

    /** Fridge expiry dates in Aurora's memory folder on the PC; product names by barcode (Open Food Facts, via the PC). */
    val fridge: com.pcc.core.commands.FridgeApi get() = object : com.pcc.core.commands.FridgeApi {
        private fun enc(s: String) = java.net.URLEncoder.encode(s, "UTF-8")
        private val list = com.pcc.core.commands.FridgeList.serializer()
        private fun body(r: com.pcc.core.commands.FridgeRequest) = json.encodeToString(com.pcc.core.commands.FridgeRequest.serializer(), r)
        override suspend fun list() = call("GET", "/fridge", list, timeoutMs = 15_000)
        override suspend fun add(item: com.pcc.core.commands.FridgeRequest) = call("POST", "/fridge", list, body(item), timeoutMs = 15_000)
        override suspend fun update(id: String, item: com.pcc.core.commands.FridgeRequest) = call("PUT", "/fridge/${enc(id)}", list, body(item), timeoutMs = 15_000)
        override suspend fun remove(id: String) = call("DELETE", "/fridge/${enc(id)}", list, timeoutMs = 15_000)
        override suspend fun product(barcode: String) = call("GET", "/fridge/product/${enc(barcode)}", com.pcc.core.commands.ProductName.serializer(), timeoutMs = 12_000)
    }

    /** The circuits Aurora designed, saved on the PC. */
    val circuits: com.pcc.core.commands.CircuitsApi get() = object : com.pcc.core.commands.CircuitsApi {
        // In a path a space is %20, not the "+" of a query.
        private fun at(id: String) = "/circuits/" + java.net.URLEncoder.encode(id, "UTF-8").replace("+", "%20")

        override suspend fun list(query: String) = call("GET", if (query.isBlank()) "/circuits" else "/circuits?q=" + java.net.URLEncoder.encode(query, "UTF-8"),
            com.pcc.core.commands.CircuitList.serializer(), timeoutMs = 15_000)
        override suspend fun page(id: String) = call("GET", at(id), com.pcc.core.commands.CircuitPage.serializer(), timeoutMs = 20_000)
        override suspend fun rename(id: String, name: String) = call("POST", at(id) + "/rename", com.pcc.core.commands.CircuitName.serializer(),
            json.encodeToString(com.pcc.core.commands.CircuitName.serializer(), com.pcc.core.commands.CircuitName(name = name)), timeoutMs = 15_000)
        override suspend fun steps(id: String) = call("GET", at(id) + "/steps", com.pcc.core.commands.CircuitSteps.serializer(), timeoutMs = 20_000)
    }

    /** Full URL of the APK the agent downloaded (GET with the same bearer token). */
    val apkUrl: String get() = baseUrl.trimEnd('/') + "/api/v1/update/apk"
}

const val OLD_AGENT_NO_LESSONS = "L'agent sul PC è vecchio: aggiorna l'agent alla 4.7.0 o successiva, poi riapri le lezioni."
