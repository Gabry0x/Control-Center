package com.pcc.app.features.home

import android.graphics.BitmapFactory
import android.util.Base64
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.OpenInNew
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.Pause
import androidx.compose.material.icons.rounded.PlayArrow
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Repeat
import androidx.compose.material.icons.rounded.RepeatOne
import androidx.compose.material.icons.rounded.Shuffle
import androidx.compose.material.icons.rounded.SkipNext
import androidx.compose.material.icons.rounded.SkipPrevious
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material.icons.automirrored.rounded.VolumeDown
import androidx.compose.material.icons.automirrored.rounded.VolumeOff
import androidx.compose.material.icons.automirrored.rounded.VolumeUp
import kotlin.math.roundToInt
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.net.ConnectionState
import com.pcc.app.net.MediaFeed
import com.pcc.app.ui.components.CardHeader
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.SkeletonLine
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.media.NowPlaying
import com.pcc.core.model.ActionDefinition
import com.pcc.core.model.Actions
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/**
 * The Spotify card. State comes from the agent's "media" events (no polling from the phone); commands go through
 * the Action Engine like any button, with an optimistic update so the UI answers immediately.
 */
@Composable
fun SpotifyWidget(large: Boolean) {
    val c = LocalContainer.current
    val feed by c.events.media.collectAsStateWithLifecycle()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()

    fun send(action: ActionDefinition, optimistic: ((NowPlaying) -> NowPlaying)? = null) {
        optimistic?.let(c.events::patchMedia)
        scope.launch {
            val r = c.engine.execute(action)
            if (!r.isSuccess && r.message.isNotBlank()) snackbar.showSnackbar(r.message)
        }
    }
    val openSpotify = { send(Actions.launch("spotify", "Apri Spotify")) }

    GlassCard(tint = Tokens.violet, contentPadding = PaddingValues(start = 16.dp, end = 12.dp, top = 14.dp, bottom = 14.dp)) {
        CardHeader("Spotify", Icons.Rounded.MusicNote, Tokens.violet) {
            IconButton(onClick = openSpotify, modifier = Modifier.size(36.dp)) {
                Icon(Icons.AutoMirrored.Rounded.OpenInNew, "Apri Spotify sul PC", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
        Spacer(Modifier.height(12.dp))
        AnimatedContent(targetState = feed.kind(), transitionSpec = { fadeIn(tween(200)) togetherWith fadeOut(tween(150)) }, label = "spotifyState") { kind ->
            when (kind) {
                FeedKind.ACTIVE -> (feed as? MediaFeed.Active)?.np?.let { np ->
                    val controls = PlayerControls(
                        onPrevious = { send(Actions.of("spotify.previous", "Brano precedente")) },
                        onToggle = { send(Actions.of("spotify.play_pause", "Play / Pause")) { it.copy(status = if (it.isPlaying) "paused" else "playing") } },
                        onNext = { send(Actions.of("spotify.next", "Brano successivo")) },
                        onShuffle = { val on = !(np.shuffle ?: false); send(Actions.of("spotify.set_shuffle", "Shuffle", "enabled" to on)) { it.copy(shuffle = on) } },
                        onRepeat = { val mode = NowPlaying.nextRepeat(np.repeat); send(Actions.of("spotify.set_repeat", "Repeat", "mode" to mode)) { it.copy(repeat = mode) } },
                        onSeek = { s -> send(Actions.of("spotify.seek", "Seek", "positionSeconds" to s)) { it.copy(positionSeconds = s) } },
                        onVolume = { v -> send(Actions.of("spotify.set_volume", "Volume Spotify", "level" to v)) { it.copy(volume = v) } },
                    )
                    if (large) ExpandedPlayer(np, controls) else CompactPlayer(np, controls)
                }
                FeedKind.IDLE -> EmptyPlayer("Nessuna riproduzione", "Avvia Spotify sul PC per controllarlo da qui.", "Apri Spotify", openSpotify)
                FeedKind.UNKNOWN -> WaitingPlayer(connection == ConnectionState.CONNECTED) {
                    scope.launch {
                        val r = c.engine.execute(Actions.of("spotify.now_playing", "Now playing"))
                        when {
                            r.isSuccess -> c.events.applyMedia(r.data)
                            r.message.contains("not running", ignoreCase = true) -> c.events.applyMedia(null)
                            else -> snackbar.showSnackbar(r.message.ifBlank { "Stato della riproduzione non disponibile" })
                        }
                    }
                }
            }
        }
    }
}

private enum class FeedKind { UNKNOWN, IDLE, ACTIVE }
private fun MediaFeed.kind() = when (this) { MediaFeed.Unknown -> FeedKind.UNKNOWN; MediaFeed.Idle -> FeedKind.IDLE; is MediaFeed.Active -> FeedKind.ACTIVE }

private class PlayerControls(
    val onPrevious: () -> Unit, val onToggle: () -> Unit, val onNext: () -> Unit, val onShuffle: () -> Unit, val onRepeat: () -> Unit,
    val onSeek: (Double) -> Unit, val onVolume: (Int) -> Unit,
)

@Composable
private fun ExpandedPlayer(np: NowPlaying, controls: PlayerControls) {
    Column(Modifier.padding(end = 4.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Cover(np.cover, 104.dp)
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f)) {
                Text(np.title.ifBlank { "Titolo sconosciuto" }, style = MaterialTheme.typography.titleLarge, maxLines = 2, overflow = TextOverflow.Ellipsis)
                Text(np.artist, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                if (np.album.isNotBlank()) Text(np.album, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Spacer(Modifier.height(8.dp))
                Row(verticalAlignment = Alignment.CenterVertically) {
                    if (np.isPlaying) { PlayingBars(Tokens.violet); Spacer(Modifier.width(8.dp)) }
                    Text(statusLabel(np.status), style = MaterialTheme.typography.labelMedium, color = if (np.isPlaying) Tokens.violet else MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
        Spacer(Modifier.height(16.dp))
        Progress(np, showTimes = true, onSeek = controls.onSeek)
        Spacer(Modifier.height(4.dp))
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.CenterVertically) {
            ToggleIcon(Icons.Rounded.Shuffle, "Shuffle", active = np.shuffle == true, enabled = np.shuffle != null, onClick = controls.onShuffle)
            IconButton(onClick = controls.onPrevious) { Icon(Icons.Rounded.SkipPrevious, "Brano precedente", Modifier.size(30.dp)) }
            PlayButton(np.isPlaying, 60.dp, controls.onToggle)
            IconButton(onClick = controls.onNext) { Icon(Icons.Rounded.SkipNext, "Brano successivo", Modifier.size(30.dp)) }
            ToggleIcon(if (np.repeat == "track") Icons.Rounded.RepeatOne else Icons.Rounded.Repeat, "Ripeti: ${np.repeat ?: "sconosciuto"}",
                active = np.repeat == "list" || np.repeat == "track", enabled = np.repeat != null, onClick = controls.onRepeat)
        }
        np.volume?.let { Spacer(Modifier.height(4.dp)); VolumeRow(it, controls.onVolume) }
    }
}

@Composable
private fun CompactPlayer(np: NowPlaying, controls: PlayerControls) {
    Column(Modifier.padding(end = 4.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Cover(np.cover, 48.dp)
            Spacer(Modifier.width(10.dp))
            Column(Modifier.weight(1f)) {
                Text(np.title.ifBlank { "Titolo sconosciuto" }, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(np.artist, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
        Spacer(Modifier.height(10.dp))
        Progress(np, showTimes = false, onSeek = controls.onSeek)
        Spacer(Modifier.height(6.dp))
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = controls.onPrevious, modifier = Modifier.size(36.dp)) { Icon(Icons.Rounded.SkipPrevious, "Brano precedente") }
            PlayButton(np.isPlaying, 44.dp, controls.onToggle)
            IconButton(onClick = controls.onNext, modifier = Modifier.size(36.dp)) { Icon(Icons.Rounded.SkipNext, "Brano successivo") }
        }
        np.volume?.let { VolumeRow(it, controls.onVolume) }
    }
}

@Composable
private fun PlayButton(playing: Boolean, size: Dp, onClick: () -> Unit) {
    FilledIconButton(onClick = onClick, modifier = Modifier.size(size),
        colors = IconButtonDefaults.filledIconButtonColors(containerColor = Color.White, contentColor = com.pcc.app.ui.theme.Palette.Background)) {
        Icon(if (playing) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, if (playing) "Pausa" else "Riproduci", Modifier.size(size * 0.5f))
    }
}

@Composable
private fun ToggleIcon(icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, active: Boolean, enabled: Boolean, onClick: () -> Unit) {
    IconButton(onClick = onClick, enabled = enabled,
        colors = IconButtonDefaults.iconButtonColors(containerColor = if (active) Tokens.violet.copy(alpha = 0.14f) else Color.Transparent)) {
        Icon(icon, label + if (active) " (attivo)" else " (disattivo)", tint = if (active) Tokens.violet else MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

/**
 * Progress bar and times. Only this composable ticks (once a second while playing); the bar itself is drawn from
 * a lambda so the tick causes a redraw, not a recomposition of the card.
 */
@Composable
private fun Progress(np: NowPlaying, showTimes: Boolean, onSeek: (Double) -> Unit) {
    var now by remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(np) {
        now = System.currentTimeMillis()
        while (np.isPlaying) { delay(1000); now = System.currentTimeMillis() }
    }
    val track = MaterialTheme.colorScheme.surfaceVariant
    val duration = np.durationSeconds
    // While the thumb is dragged the bar follows the finger; the seek is sent when it is released.
    var dragging by remember(np.trackKey) { mutableStateOf<Float?>(null) }
    val fraction = dragging ?: np.progressAt(now)
    if (np.canSeek && duration != null && duration > 0) {
        Slider(
            value = fraction, onValueChange = { dragging = it },
            onValueChangeFinished = { dragging?.let { onSeek(it * duration) }; dragging = null },
            colors = SliderDefaults.colors(thumbColor = Color.White, activeTrackColor = Tokens.violet, inactiveTrackColor = track),
            modifier = Modifier.fillMaxWidth().height(28.dp).semantics { contentDescription = "Posizione nel brano" },
        )
    } else Canvas(Modifier.fillMaxWidth().height(5.dp).semantics { contentDescription = "Avanzamento ${(fraction * 100).toInt()}%" }) {
        val r = CornerRadius(size.height / 2)
        drawRoundRect(track, cornerRadius = r)
        if (fraction > 0f) drawRoundRect(Brush.horizontalGradient(listOf(Tokens.violet, Tokens.cyan)), size = Size(size.width * fraction, size.height), cornerRadius = r)
    }
    if (showTimes) {
        Spacer(Modifier.height(6.dp))
        Row(Modifier.fillMaxWidth()) {
            val shown = dragging?.let { f -> duration?.let { it * f } } ?: np.positionAt(now)
            Text(NowPlaying.formatTime(shown), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.weight(1f))
            Text(NowPlaying.formatTime(np.durationSeconds), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

/** Spotify's own volume (Windows mixer). Sent when the finger is lifted, not on every step. */
@Composable
private fun VolumeRow(volume: Int, onChange: (Int) -> Unit) {
    var local by remember(volume) { mutableStateOf<Float?>(null) }
    val value = local ?: (volume / 100f)
    Row(verticalAlignment = Alignment.CenterVertically) {
        Icon(when { value <= 0f -> Icons.AutoMirrored.Rounded.VolumeOff; value < 0.5f -> Icons.AutoMirrored.Rounded.VolumeDown; else -> Icons.AutoMirrored.Rounded.VolumeUp },
            null, tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(20.dp))
        Slider(
            value = value, onValueChange = { local = it },
            onValueChangeFinished = { local?.let { onChange((it * 100).roundToInt()) } },
            colors = SliderDefaults.colors(thumbColor = Color.White, activeTrackColor = Tokens.violet, inactiveTrackColor = MaterialTheme.colorScheme.surfaceVariant),
            modifier = Modifier.weight(1f).height(28.dp).padding(horizontal = 8.dp).semantics { contentDescription = "Volume Spotify" },
        )
        Text("${(value * 100).roundToInt()}%", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.width(40.dp))
    }
}

/** Album art, decoded off the main thread and only when the cover changes. */
@Composable
private fun Cover(base64: String?, size: Dp) {
    val bitmap by produceState<ImageBitmap?>(null, base64) {
        value = if (base64 == null) null else withContext(Dispatchers.Default) {
            runCatching {
                val bytes = Base64.decode(base64, Base64.DEFAULT)
                BitmapFactory.decodeByteArray(bytes, 0, bytes.size)?.asImageBitmap()
            }.getOrNull()
        }
    }
    val shape = RoundedCornerShape(if (size > 64.dp) 16.dp else 10.dp)
    Box(
        Modifier.size(size).clip(shape).background(Brush.linearGradient(listOf(Tokens.violet.copy(alpha = 0.55f), Tokens.violet.copy(alpha = 0.55f)))),
        contentAlignment = Alignment.Center,
    ) {
        val b = bitmap
        if (b != null) Image(b, "Copertina", Modifier.size(size), contentScale = ContentScale.Crop)
        else Icon(Icons.Rounded.MusicNote, null, tint = Color.White.copy(alpha = 0.85f), modifier = Modifier.size(size * 0.4f))
    }
}

/** Three small bars bouncing while music plays (only composed while playing). */
@Composable
private fun PlayingBars(color: Color) {
    val t = rememberInfiniteTransition(label = "bars")
    val heights = listOf(0, 180, 360).map { offset ->
        t.animateFloat(0.3f, 1f, infiniteRepeatable(tween(520, delayMillis = offset), RepeatMode.Reverse), label = "bar$offset")
    }
    Canvas(Modifier.size(width = 14.dp, height = 12.dp)) {
        val w = size.width / 5
        heights.forEachIndexed { i, h ->
            val bh = size.height * h.value
            drawRoundRect(color, topLeft = androidx.compose.ui.geometry.Offset(i * 2 * w, size.height - bh), size = Size(w, bh), cornerRadius = CornerRadius(w / 2))
        }
    }
}

@Composable
private fun EmptyPlayer(title: String, detail: String, action: String, onAction: () -> Unit) = Column {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Cover(null, 56.dp)
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleSmall)
            Text(detail, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
    Spacer(Modifier.height(10.dp))
    OutlinedButton(onClick = onAction) { Text(action) }
}

@Composable
private fun WaitingPlayer(connected: Boolean, onCheck: () -> Unit) {
    // The agent sends the first media event right after connecting; if none arrives, it is an older agent or the
    // Spotify module is disabled.
    var waitedLong by remember(connected) { mutableStateOf(false) }
    LaunchedEffect(connected) { if (connected) { delay(4000); waitedLong = true } }
    Column { when {
        !connected -> Text("Collegati al PC per vedere cosa sta suonando.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        !waitedLong -> Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(56.dp).clip(RoundedCornerShape(10.dp)).background(MaterialTheme.colorScheme.surfaceVariant))
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                SkeletonLine(Modifier.fillMaxWidth(0.7f)); SkeletonLine(Modifier.fillMaxWidth(0.45f))
            }
        }
        else -> {
            Text("Aggiornamenti in tempo reale non disponibili", style = MaterialTheme.typography.titleSmall)
            Text("Aggiorna l'agent sul PC o abilita il modulo Spotify in Plugin.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Spacer(Modifier.height(8.dp))
            OutlinedButton(onClick = onCheck) { Icon(Icons.Rounded.Refresh, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Controlla ora") }
        }
    } }
}

private fun statusLabel(status: String) = when (status) {
    "playing" -> "In riproduzione"; "paused" -> "In pausa"; "stopped" -> "Fermo"; "changing" -> "Caricamento…"; else -> status.replaceFirstChar { it.uppercase() }
}
