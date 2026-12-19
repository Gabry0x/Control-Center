package com.pcc.app.data

import com.pcc.core.net.HttpTransport
import com.pcc.core.smarthome.SmartLifeDirect
import com.pcc.core.smarthome.SmartLifeTokenStore
import com.pcc.core.smarthome.SmartLifeTokens
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.serialization.json.Json

/**
 * This phone's own Smart Life login: lights and plugs work through the Smart Life cloud even with the PC off or
 * away from home. Tokens live only in [SecretStore] (encrypted with the Android Keystore).
 */
class SmartLifePhone(private val secrets: SecretStore, http: HttpTransport) {
    private val _linked = MutableStateFlow(secrets.has(KEY))
    val linked: StateFlow<Boolean> = _linked.asStateFlow()

    private val store = object : SmartLifeTokenStore {
        override fun load(): SmartLifeTokens? =
            secrets.get(KEY)?.let { runCatching { Json.decodeFromString(SmartLifeTokens.serializer(), it) }.getOrNull() }
        override fun save(tokens: SmartLifeTokens?) {
            secrets.put(KEY, tokens?.let { Json.encodeToString(SmartLifeTokens.serializer(), it) })
            _linked.value = tokens != null
        }
    }

    val cloud = SmartLifeDirect(http, store)

    fun logout() = cloud.logout()

    private companion object { const val KEY = "smartlife_phone_tokens" }
}
