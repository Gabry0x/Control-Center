package com.pcc.app.features.push

import android.content.Context
import android.util.Base64
import com.google.firebase.FirebaseApp
import com.google.firebase.FirebaseOptions
import com.google.firebase.messaging.FirebaseMessaging
import com.pcc.app.data.SecretStore
import com.pcc.core.agent.AgentClient
import com.pcc.core.push.PushClientConfig
import com.pcc.core.push.PushStatus
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.serialization.json.Json
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * Notifications from the PC with the app closed: Firebase Cloud Messaging of the user's own Firebase project. The
 * project's public ids come from the PC (no google-services.json is built into the app), Firebase is started by hand
 * with them, and this phone gives each paired PC its Firebase token plus a key of its own (32 random bytes kept in the
 * Android Keystore-protected [SecretStore]): the PC encrypts every notification with that key.
 */
class PushManager(private val context: Context, private val secrets: SecretStore, private val log: (String) -> Unit = {}) {
    private val prefs = context.getSharedPreferences("pcc_push", Context.MODE_PRIVATE)
    private val json = Json { ignoreUnknownKeys = true }

    /** Starts Firebase with the saved project, if any (also from the Application, before a message is handled). */
    fun start(): Boolean {
        val config = prefs.getString(CONFIG, null)?.let { runCatching { json.decodeFromString(PushClientConfig.serializer(), it) }.getOrNull() } ?: return false
        return init(config)
    }

    private fun init(config: PushClientConfig): Boolean = runCatching {
        val existing = FirebaseApp.getApps(context).firstOrNull { it.name == FirebaseApp.DEFAULT_APP_NAME }
        if (existing != null) {
            if (existing.options.projectId == config.projectId && existing.options.applicationId == config.appId) return true
            existing.delete() // the user linked another Firebase project on the PC
        }
        FirebaseApp.initializeApp(context, FirebaseOptions.Builder()
            .setProjectId(config.projectId).setApplicationId(config.appId).setApiKey(config.apiKey).setGcmSenderId(config.senderId).build())
        true
    }.onFailure { log("Firebase non avviato: ${it.message}") }.getOrDefault(false)

    /** Keys of every PC this phone registered with: a message is decrypted with the one that opens it. */
    fun keys(): List<ByteArray> = (prefs.getStringSet(PCS, emptySet()) ?: emptySet())
        .mapNotNull { secrets.get(keyName(it)) }.map { Base64.decode(it, Base64.NO_WRAP) }

    private fun keyName(agentId: String) = "push_key_$agentId"

    private fun keyFor(agentId: String): String = secrets.get(keyName(agentId)) ?: Base64.encodeToString(com.pcc.core.push.PushCrypto.newKey(), Base64.NO_WRAP).also {
        secrets.put(keyName(agentId), it)
        prefs.edit().putStringSet(PCS, (prefs.getStringSet(PCS, emptySet()) ?: emptySet()) + agentId).apply()
    }

    /** A new token from Firebase: every PC is told again at the next connection. */
    fun onNewToken(token: String) { prefs.edit().putString(TOKEN, token).putStringSet(REGISTERED, emptySet()).apply() }

    /**
     * After each connection to a PC: reads its notification settings, starts Firebase with its project and registers
     * this phone when the PC does not know it yet or the token changed. Returns the PC's status (null for an old agent).
     */
    suspend fun sync(agent: AgentClient, agentId: String): PushStatus? {
        var status = runCatching { agent.pushStatus() }.getOrNull() ?: return null
        val config = status.client
        if (!status.configured || config == null) return status
        prefs.edit().putString(CONFIG, json.encodeToString(PushClientConfig.serializer(), config)).apply()
        if (!init(config)) return status
        val token = runCatching { currentToken() }.onFailure { log("Token Firebase non disponibile: ${it.message}") }.getOrNull() ?: return status
        val registered = prefs.getStringSet(REGISTERED, emptySet()) ?: emptySet()
        val mark = "$agentId:${token.hashCode()}"
        if (!status.thisDevice || mark !in registered) {
            status = agent.registerPush(token, keyFor(agentId))
            prefs.edit().putString(TOKEN, token).putStringSet(REGISTERED, registered.filterNot { it.startsWith("$agentId:") }.toSet() + mark).apply()
            log("Notifiche registrate su questo PC")
        }
        return status
    }

    /** This phone stops receiving notifications from the PC. */
    suspend fun unregister(agent: AgentClient, agentId: String): PushStatus {
        val status = agent.unregisterPush()
        prefs.edit().putStringSet(REGISTERED, (prefs.getStringSet(REGISTERED, emptySet()) ?: emptySet()).filterNot { it.startsWith("$agentId:") }.toSet()).apply()
        return status
    }

    private suspend fun currentToken(): String = suspendCancellableCoroutine { cont ->
        FirebaseMessaging.getInstance().token.addOnCompleteListener { task ->
            if (task.isSuccessful && task.result != null) cont.resume(task.result) else cont.resumeWithException(task.exception ?: IllegalStateException("nessun token"))
        }
    }

    private companion object {
        const val CONFIG = "firebase_config"
        const val TOKEN = "token"
        const val REGISTERED = "registered"
        const val PCS = "pcs"
    }
}
