package com.pcc.core.transfer

import com.pcc.core.model.ActionJson
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import java.security.MessageDigest

/**
 * What a phone or tablet leaves on the paired PC so that a new device of the same person starts ready
 * ("Passa le impostazioni a un nuovo dispositivo", 2.12.0).
 *
 * Aurora's own accounts (Gemini, ChatGPT, FreeLLMAPI, Google, Spotify, Smart Life…) already live on the PC and need
 * nothing here. This carries only what is kept on the device: app settings (dashboard, theme, AI rules), buttons and
 * sections, Aurora's voice choice and the app-side AI keys. Never the PC pairing token (each device gets its own),
 * never device-only data such as its position, and never tokens that rotate (Spotify on the phone).
 */
@Serializable
data class DeviceProfile(
    val format: Int = FORMAT,
    /** App settings without the device-only fields ([DEVICE_ONLY_SETTINGS]). */
    val settings: JsonObject = JsonObject(emptyMap()),
    /** Sections, buttons and macros (Workspace JSON); null = keep the new device's own. */
    val workspace: JsonElement? = null,
    /** Secret name → value, only names accepted by [isShareableSecret]. */
    val secrets: Map<String, String> = emptyMap(),
    /** Small device preferences (Aurora's voice and spoken answers). */
    val prefs: Map<String, String> = emptyMap(),
) {
    companion object {
        const val FORMAT = 1

        /** Settings that describe this device, not the person: kept on the new device as they are. */
        val DEVICE_ONLY_SETTINGS = setOf("pcs", "activePcId", "location", "weather", "locationPermissionAsked", "profileShared")

        /** Preferences that follow the person to a new device. */
        val SHAREABLE_PREFS = setOf("cloud_voice", "speak_replies")

        /**
         * App-side AI keys follow the person. Pairing tokens are per device and Spotify's phone login uses refresh
         * tokens that rotate (copying one would log the other device out), so neither is ever shared.
         */
        fun isShareableSecret(name: String) = name.startsWith("ai_key_")

        /** [settings] without the device-only fields. */
        fun portable(settings: JsonObject) = JsonObject(settings.filterKeys { it !in DEVICE_ONLY_SETTINGS })

        /** The new device's settings: everything from [incoming], except the device-only fields kept from [local]. */
        fun mergeSettings(local: JsonObject, incoming: JsonObject): JsonObject =
            JsonObject(portable(incoming) + local.filterKeys { it in DEVICE_ONLY_SETTINGS })

        /** A profile with only what may travel (used both when sending and when applying one received). */
        fun clean(p: DeviceProfile) = p.copy(
            settings = portable(p.settings),
            workspace = p.workspace?.takeUnless { it is JsonNull },
            secrets = p.secrets.filter { (k, v) -> isShareableSecret(k) && v.isNotBlank() },
            prefs = p.prefs.filterKeys { it in SHAREABLE_PREFS },
        )

        /** Stable fingerprint of a profile: a copy is sent to the PC again only when it changes. Never logged. */
        fun fingerprint(p: DeviceProfile): String {
            val text = ActionJson.json.encodeToString(serializer(), clean(p).copy(secrets = clean(p).secrets.toSortedMap(), prefs = clean(p).prefs.toSortedMap()))
            return MessageDigest.getInstance("SHA-256").digest(text.toByteArray()).joinToString("") { "%02x".format(it) }
        }
    }
}

/** A profile found on the PC, left by another device ([deviceName]) at [updatedAt] (ISO-8601). */
@Serializable
data class SharedProfile(val deviceName: String = "", val updatedAt: String = "", val profile: DeviceProfile = DeviceProfile())

/** Pairing link for a new device, shown as a QR code by a device already paired (POST /api/v1/pair/invite). */
@Serializable
data class PairInvite(val uri: String, val code: String, val expiresInMinutes: Int = 10, val png: String? = null)
