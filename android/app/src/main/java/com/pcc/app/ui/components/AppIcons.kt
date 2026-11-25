package com.pcc.app.ui.components

import android.graphics.BitmapFactory
import android.util.Base64
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.engine.ActionEngine
import com.pcc.core.model.Actions
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull

/**
 * Real application icons (Chrome, Discord, Spotify…) extracted by the PC agent. Each name is fetched once per
 * session; a missing icon is asked again after [RETRY_MISSING_MS] (the app may have been started or installed
 * meanwhile), and the letter fallback is shown in between.
 */
class AppIconCache(private val engine: ActionEngine, private val scope: CoroutineScope) {
    private val _icons = MutableStateFlow<Map<String, ImageBitmap?>>(emptyMap())
    val icons: StateFlow<Map<String, ImageBitmap?>> = _icons.asStateFlow()
    private val inFlight = mutableSetOf<String>()
    private val missingAt = mutableMapOf<String, Long>()

    fun key(name: String) = name.trim().lowercase()

    fun request(name: String) {
        val k = key(name)
        if (k.isEmpty()) return
        if (k in _icons.value && (_icons.value[k] != null || System.currentTimeMillis() - (missingAt[k] ?: 0L) < RETRY_MISSING_MS)) return
        if (!inFlight.add(k)) return
        scope.launch {
            val r = engine.execute(Actions.of("application.icon", "Icona $name", "application" to name, "size" to 96))
            val png = ((r.data as? JsonObject)?.get("png") as? JsonPrimitive)?.contentOrNull
            val bitmap = png?.let {
                withContext(Dispatchers.Default) {
                    runCatching { Base64.decode(it, Base64.DEFAULT).let { b -> BitmapFactory.decodeByteArray(b, 0, b.size)?.asImageBitmap() } }.getOrNull()
                }
            }
            // An agent without the action, or a disconnected PC, should be retried later; "no icon" is final.
            if (r.isSuccess || r.message.startsWith("No icon")) {
                if (bitmap == null) missingAt[k] = System.currentTimeMillis()
                _icons.update { it + (k to bitmap) }
            }
            inFlight.remove(k)
        }
    }

    fun clear() { _icons.value = emptyMap(); missingAt.clear() }

    companion object { const val RETRY_MISSING_MS = 2 * 60_000L }
}

/** Icon of [name] from the PC, or a rounded tile with its initial while loading / when there is none. */
@Composable
fun AppIcon(name: String, size: Dp = 28.dp, fallbackColor: androidx.compose.ui.graphics.Color = Tokens.violet) {
    val c = LocalContainer.current
    val icons by c.appIcons.icons.collectAsStateWithLifecycle()
    val connection by c.events.state.collectAsStateWithLifecycle()
    // Retry when the agent's action list arrives (right after connecting the engine may not know the action yet).
    val actions by c.engine.remoteDescriptors.collectAsStateWithLifecycle()
    val bitmap = icons[c.appIcons.key(name)]
    LaunchedEffect(name, connection, actions.size, bitmap == null) {
        // While there is no icon, ask again from time to time (the cache decides when a retry is due).
        while (connection == ConnectionState.CONNECTED && actions.isNotEmpty()) {
            c.appIcons.request(name)
            if (bitmap != null) break
            kotlinx.coroutines.delay(AppIconCache.RETRY_MISSING_MS + 1000)
        }
    }
    if (bitmap != null) {
        Image(bitmap, null, Modifier.size(size), contentScale = ContentScale.Fit)
    } else {
        Box(Modifier.size(size).clip(RoundedCornerShape(size / 3)).background(fallbackColor.copy(alpha = 0.18f)), contentAlignment = Alignment.Center) {
            Text(name.take(1).uppercase(), style = MaterialTheme.typography.labelLarge, color = fallbackColor)
        }
    }
}
