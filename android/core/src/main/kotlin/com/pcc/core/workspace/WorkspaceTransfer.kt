package com.pcc.core.workspace

import com.pcc.core.model.ActionJson
import com.pcc.core.model.Workspace
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException

/** Non-secret settings that travel with an exported workspace. API keys and pairing tokens are never exported. */
@Serializable
data class PortableSettings(
    val aiProvider: String? = null,
    val aiModel: String? = null,
    val aiBaseUrl: String? = null,
    val aiMode: String? = null,
    val theme: String? = null,
    val pairedPcs: List<PortablePc> = emptyList(),
)

@Serializable
data class PortablePc(val name: String, val host: String, val port: Int, val certificateSha256: String? = null)

@Serializable
data class WorkspaceBundle(
    val format: String = FORMAT,
    val exportedAt: String,
    val appVersion: String,
    val workspace: Workspace,
    val settings: PortableSettings = PortableSettings(),
) {
    companion object { const val FORMAT = "pcc-workspace/1" }
}

object WorkspaceTransfer {
    private val secretLike = Regex("(?i)(sk-[a-z0-9_-]{16,}|sk-ant-[a-z0-9_-]{10,}|AIza[0-9A-Za-z_-]{20,}|gh[pousr]_[A-Za-z0-9]{20,})")

    fun export(workspace: Workspace, settings: PortableSettings, appVersion: String, now: String): String {
        val text = ActionJson.pretty.encodeToString(WorkspaceBundle.serializer(), WorkspaceBundle(exportedAt = now, appVersion = appVersion, workspace = workspace, settings = settings))
        // Defense in depth: refuse to write anything that looks like a credential.
        check(!secretLike.containsMatchIn(text)) { "Export aborted: the workspace contains something that looks like an API key or token" }
        return text
    }

    fun import(text: String): WorkspaceBundle {
        val bundle = try {
            ActionJson.json.decodeFromString(WorkspaceBundle.serializer(), text)
        } catch (e: SerializationException) {
            throw IllegalArgumentException("Not a valid PC Control Center workspace file: ${e.message}", e)
        } catch (e: IllegalArgumentException) {
            throw IllegalArgumentException("Not a valid PC Control Center workspace file: ${e.message}", e)
        }
        require(bundle.format == WorkspaceBundle.FORMAT) { "Unsupported format '${bundle.format}'" }
        val ws = WorkspaceValidator.migrate(bundle.workspace)
        val errors = WorkspaceValidator.validate(ws)
        require(errors.isEmpty()) { "Invalid workspace: " + errors.joinToString("; ") }
        return bundle.copy(workspace = ws)
    }
}
