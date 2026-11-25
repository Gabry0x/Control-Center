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
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put

/** A PC the phone is paired with. The token is kept in secure storage, never in this record. */
@Serializable
data class PairedPc(
    val agentId: String,
    val name: String,
    val host: String,
    val port: Int = 5287,
    val certificateSha256: String? = null,
)

@Serializable
data class AgentInfo(val name: String, val agentId: String, val apiVersion: String, val version: String, val platform: String, val certificateSha256: String? = null)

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
        return call("POST", "/actions/execute", ActionResult.serializer(), body, timeoutMs = 90_000)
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
    suspend fun security(): SecurityOptions = call("GET", "/security", SecurityOptions.serializer())
    suspend fun updateSecurity(o: SecurityOptions): SecurityOptions = call("PUT", "/security", SecurityOptions.serializer(), json.encodeToString(SecurityOptions.serializer(), o))

    // ---- JARVIS (assistant running on the PC) ------------------------------------------------
    private suspend fun jarvis(method: String, path: String, body: JsonObject? = null, timeoutMs: Long = 30_000): JsonElement =
        call(method, "/jarvis$path", JsonElement.serializer(), body?.toString() ?: if (method == "GET" || method == "DELETE") null else "{}", timeoutMs = timeoutMs)

    suspend fun jarvisState(): JsonElement = jarvis("GET", "/state")
    /** A typed request. Long timeout: the AI may chain several tools. */
    suspend fun jarvisAsk(text: String): JsonElement = jarvis("POST", "/ask", buildJsonObject { put("text", text) }, timeoutMs = 240_000)
    suspend fun jarvisListen(): JsonElement = jarvis("POST", "/listen")
    suspend fun jarvisStop(): JsonElement = jarvis("POST", "/stop")
    suspend fun jarvisClear(): JsonElement = jarvis("POST", "/clear")
    suspend fun jarvisClearMemory(): JsonElement = jarvis("DELETE", "/memory")
    suspend fun jarvisConfirm(id: String, approve: Boolean): JsonElement = jarvis("POST", "/confirm/$id", buildJsonObject { put("approve", approve) })
    suspend fun jarvisDiagnostics(): JsonElement = jarvis("GET", "/diagnostics")
    suspend fun jarvisSettings(): JsonElement = jarvis("GET", "/settings")
    suspend fun jarvisUpdateSettings(changes: JsonObject): JsonElement = jarvis("PUT", "/settings", changes)
    suspend fun jarvisTest(): JsonElement = jarvis("POST", "/test", timeoutMs = 20_000)
    /** Comparative test of models on the PC (real requests: can take minutes with local models). */
    suspend fun jarvisEvaluate(models: List<String>): JsonElement =
        jarvis("POST", "/eval", buildJsonObject { put("models", kotlinx.serialization.json.JsonArray(models.map { kotlinx.serialization.json.JsonPrimitive(it) })) }, timeoutMs = 900_000)
    /** Last tool executions (tool, arguments, status, duration). */
    suspend fun jarvisTrace(): JsonElement = jarvis("GET", "/trace")
}
