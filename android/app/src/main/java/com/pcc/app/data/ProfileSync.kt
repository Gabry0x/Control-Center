package com.pcc.app.data

import android.content.Context
import com.pcc.app.features.jarvis.CloudPreset
import com.pcc.app.features.jarvis.PhoneVoice
import com.pcc.core.agent.AgentClient
import com.pcc.core.ai.ProviderType
import com.pcc.core.model.ActionJson
import com.pcc.core.model.Workspace
import com.pcc.core.transfer.DeviceProfile
import com.pcc.core.workspace.WorkspaceRepository
import kotlinx.serialization.json.jsonObject

/**
 * "Passa le impostazioni a un nuovo dispositivo" (2.11.1).
 *
 * Every phone or tablet already set up leaves a copy of its settings on the paired PC whenever they change (the agent
 * keeps it encrypted). A device paired for the first time downloads the most recent copy of another device at its
 * first connection and applies it, so it starts with the same Home, buttons, voice and app AI keys. Aurora's accounts
 * live on the PC and need no copy. Nothing of the profile is ever written to the diagnostics log.
 */
class ProfileSync(
    context: Context,
    private val settings: SettingsStore,
    private val workspace: WorkspaceRepository,
    private val secrets: SecretStore,
    private val voice: () -> PhoneVoice,
    private val log: (String) -> Unit,
) {
    private val prefs = context.getSharedPreferences("profile_sync", Context.MODE_PRIVATE)

    /** This device's profile as it would travel. */
    fun current(): DeviceProfile {
        val s = ActionJson.json.encodeToJsonElement(AppSettings.serializer(), settings.current).jsonObject
        val keys = ProviderType.entries.mapNotNull { p -> SecretStore.aiKey(p.name).let { n -> secrets.get(n)?.let { n to it } } }.toMap()
        val v = voice()
        return DeviceProfile.clean(DeviceProfile(
            settings = s,
            workspace = ActionJson.json.encodeToJsonElement(Workspace.serializer(), workspace.current),
            secrets = keys,
            prefs = mapOf("cloud_voice" to (v.cloudPreset.value?.id ?: "phone"), "speak_replies" to v.speakReplies.value.toString()),
        ))
    }

    /**
     * Called at each connection to [agentId]. A device not set up yet first takes the settings left by another device
     * (or, when there are none, simply becomes set up); a set-up device sends its copy when it changed.
     * Returns the name of the device whose settings were applied, if any.
     */
    suspend fun onConnected(agent: AgentClient, agentId: String): String? {
        if (!settings.current.profileShared) {
            val shared = agent.latestProfile() // a network error throws: retried at the next connection
            val from = shared?.let { apply(it.profile); it.deviceName.ifBlank { "un altro dispositivo" } }
            settings.update { it.copy(profileShared = true) }
            log(if (from != null) "Settings copied from $from" else "No other device has left settings on this PC")
            uploadIfChanged(agent, agentId)
            return from
        }
        uploadIfChanged(agent, agentId)
        return null
    }

    /** Sends this device's copy to the PC when it differs from the last one sent there. */
    suspend fun uploadIfChanged(agent: AgentClient, agentId: String) {
        if (!settings.current.profileShared) return
        val profile = current()
        val print = DeviceProfile.fingerprint(profile)
        if (prefs.getString("sent_$agentId", null) == print) return
        runCatching { agent.uploadProfile(profile) }
            .onSuccess { prefs.edit().putString("sent_$agentId", print).apply(); log("Settings copy saved on the PC") }
            .onFailure { log("Cannot save the settings copy on the PC: ${it.message}") }
    }

    /** Applies a profile from another device, keeping this device's PCs, position and pairing. */
    suspend fun apply(incoming: DeviceProfile) {
        val p = DeviceProfile.clean(incoming)
        settings.update { local ->
            val localJson = ActionJson.json.encodeToJsonElement(AppSettings.serializer(), local).jsonObject
            val merged = DeviceProfile.mergeSettings(localJson, p.settings)
            runCatching { AppSettings.migrate(ActionJson.json.decodeFromJsonElement(AppSettings.serializer(), merged)) }.getOrDefault(local)
                .copy(profileShared = true)
        }
        p.workspace?.let { w -> runCatching { ActionJson.json.decodeFromJsonElement(Workspace.serializer(), w) }.getOrNull()?.let(workspace::replaceAll) }
        p.secrets.forEach { (k, v) -> secrets.put(k, v) }
        val v = voice()
        p.prefs["speak_replies"]?.toBooleanStrictOrNull()?.let(v::setSpeakReplies)
        p.prefs["cloud_voice"]?.let { id -> v.setCloudPreset(CloudPreset.byId(id)) }
    }
}
