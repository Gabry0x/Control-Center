package com.pcc.core.push

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/** Public ids of the user's Firebase project (from google-services.json), handed over by the PC. Nothing secret. */
@Serializable
data class PushClientConfig(val projectId: String, val appId: String, val apiKey: String, val senderId: String)

/** Which notifications the PC sends (Impostazioni → Notifiche). Times are HH:mm on the PC's clock. */
@Serializable
data class PushOptions(
    val reminders: Boolean = true,
    val briefing: Boolean = true,
    val briefingTime: String = "07:30",
    val research: Boolean = true,
    val questions: Boolean = true,
    val mail: Boolean = true,
    val calendar: Boolean = true,
    val calendarLeadMinutes: Int = 15,
    /** Food in the fridge about to expire, once a day at [fridgeTime], [fridgeDays] days ahead. */
    val fridge: Boolean = true,
    val fridgeTime: String = "09:00",
    val fridgeDays: Int = 2,
    val quiet: Boolean = true,
    val quietFrom: String = "23:00",
    val quietTo: String = "07:00",
)

/** GET/PUT /api/v1/push/…: the PC's side of the notifications. */
@Serializable
data class PushStatus(
    val configured: Boolean = false,
    val projectId: String? = null,
    val devices: Int = 0,
    val thisDevice: Boolean = false,
    val lastError: String? = null,
    val lastSent: String? = null,
    val options: PushOptions = PushOptions(),
    val client: PushClientConfig? = null,
    val sent: Int? = null,
)

/** A reminder or timer still to ring (GET /api/v1/push/reminders). */
@Serializable
data class ReminderItem(val id: String, val text: String, val timer: Boolean = false, val due: String = "", val `when`: String = "")

/** What a notification says, once decrypted on the phone. */
@Serializable
data class PushPayload(val kind: String, val title: String, val body: String = "", val tag: String = "", val at: Long = 0)

/**
 * Notifications travel through Google's Firebase as data messages encrypted with AES-256-GCM: the key is made by this
 * phone and given only to the paired PC, so Google carries them but cannot read them. Layout of the "e" field:
 * base64(nonce 12 bytes | ciphertext | tag 16 bytes), associated data "pcc-push-v1" (the same as the agent's).
 */
object PushCrypto {
    private val aad = "pcc-push-v1".toByteArray(Charsets.UTF_8)
    private val json = Json { ignoreUnknownKeys = true }

    fun newKey(): ByteArray = ByteArray(32).also { java.security.SecureRandom().nextBytes(it) }

    fun decrypt(key: ByteArray, data: String): PushPayload {
        val raw = Base64.getDecoder().decode(data)
        require(raw.size > 28) { "message too short" }
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(key, "AES"), GCMParameterSpec(128, raw, 0, 12))
        cipher.updateAAD(aad)
        val plain = cipher.doFinal(raw, 12, raw.size - 12)
        return json.decodeFromString(PushPayload.serializer(), String(plain, Charsets.UTF_8))
    }

    /** Same format as the agent, for tests. */
    fun encrypt(key: ByteArray, payload: PushPayload): String {
        val nonce = ByteArray(12).also { java.security.SecureRandom().nextBytes(it) }
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec(key, "AES"), GCMParameterSpec(128, nonce))
        cipher.updateAAD(aad)
        return Base64.getEncoder().encodeToString(nonce + cipher.doFinal(json.encodeToString(PushPayload.serializer(), payload).toByteArray(Charsets.UTF_8)))
    }

    /** "HH:mm" check for the time fields of the settings. */
    fun isTime(text: String): Boolean = Regex("""^([01]?\d|2[0-3]):[0-5]\d$""").matches(text.trim())
}
