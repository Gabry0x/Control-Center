package com.pcc.app.features.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.VolumeOff
import androidx.compose.material.icons.automirrored.rounded.VolumeUp
import androidx.compose.material.icons.rounded.Apps
import androidx.compose.material.icons.rounded.ExpandMore
import androidx.compose.material.icons.rounded.Forum
import androidx.compose.material.icons.rounded.Headphones
import androidx.compose.material.icons.rounded.Memory
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material.icons.rounded.MicOff
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material.icons.rounded.PlaylistPlay
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.SportsEsports
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material.icons.rounded.GraphicEq
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.CardHeader
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.IconBadge
import com.pcc.app.ui.components.SkeletonLine
import com.pcc.app.ui.components.NeonFader
import com.pcc.app.ui.components.MixerLevels
import com.pcc.app.ui.components.MixerMeter
import com.pcc.app.ui.components.WaveMeter
import androidx.lifecycle.repeatOnLifecycle
import androidx.compose.foundation.layout.heightIn
import com.pcc.app.ui.theme.Tokens
import com.pcc.app.ui.theme.readableAccent
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import com.pcc.core.model.Actions
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlin.math.roundToInt

private data class SonarChannel(val id: String, val label: String, val icon: ImageVector, val color: Color)

private val sonarChannels = listOf(
    SonarChannel("master", "Master", Icons.Rounded.Headphones, Tokens.violet),
    SonarChannel("gaming", "Gioco", Icons.Rounded.SportsEsports, Tokens.cyan),
    SonarChannel("chat", "Chat", Icons.Rounded.Forum, Tokens.cyanLight),
    SonarChannel("media", "Media", Icons.Rounded.MusicNote, Tokens.violetLight),
    SonarChannel("aux", "Aux", Icons.Rounded.PlaylistPlay, Tokens.violetLight),
    SonarChannel("microphone", "Microfono", Icons.Rounded.Mic, Tokens.cyan),
)

private class ChannelState(val volume: Int?, val muted: Boolean, val unavailable: Boolean)
private class SonarStatus(val source: String, val mode: String?, val channels: Map<String, ChannelState>, val presets: Map<String, String>)

private fun parseSonar(data: Any?): SonarStatus? {
    val o = data as? JsonObject ?: return null
    val ch = o["channels"] as? JsonObject ?: return null
    val channels = ch.mapValues { (_, v) ->
        ChannelState(v.at("volume").num()?.roundToInt(), v.at("muted").str() == "true", v.at("unavailable") != null)
    }
    val presets = (o["presets"] as? JsonObject)?.mapValues { (_, v) -> v.str().orEmpty() }.orEmpty()
    return SonarStatus(o.at("source").str() ?: "sonar", o.at("mode").str(), channels, presets)
}

/**
 * SteelSeries Sonar mixer: volume and mute of master and each channel, plus the EQ preset of Game and Mic.
 * Loaded when connected and after each change (no polling).
 */
@Composable
internal fun SonarWidget(large: Boolean) {
    val c = LocalContainer.current
    val connection by c.events.state.collectAsStateWithLifecycle()
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var status by remember { mutableStateOf<SonarStatus?>(null) }
    var error by remember { mutableStateOf<String?>(null) }

    fun load() = scope.launch {
        val r = c.engine.execute(Actions.of("sonar.status", "Sonar"))
        if (r.isSuccess) { status = parseSonar(r.data); error = null } else error = r.message.ifBlank { "Sonar non disponibile" }
    }
    fun exec(type: String, name: String, vararg params: Pair<String, Any?>, refresh: Boolean = true) = scope.launch {
        val r = c.engine.execute(Actions.of(type, name, *params))
        if (!r.isSuccess) snackbar.showSnackbar(r.message.ifBlank { "Operazione non riuscita" })
        if (refresh) load()
    }
    // Load when connected AND the PC's action list is known (it arrives a moment after the connection).
    val pcActions by c.engine.remoteDescriptors.collectAsStateWithLifecycle()
    val sonarKnown = pcActions.any { it.type == "sonar.status" }
    LaunchedEffect(connection, sonarKnown) { if (connection == ConnectionState.CONNECTED) load() }
    // Live levels for the meters, only while the widget is on screen and the app is visible.
    val levels = remember { MixerLevels(sonarChannels.map { it.id }) }
    val lifecycle = androidx.lifecycle.compose.LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(connection, sonarKnown) {
        if (connection != ConnectionState.CONNECTED || !sonarKnown) return@LaunchedEffect
        lifecycle.repeatOnLifecycle(androidx.lifecycle.Lifecycle.State.STARTED) {
            try { c.audioLevels().collect { levels.push(it) } } finally { levels.push(emptyMap()) }
        }
    }

    GlassCard(tint = Tokens.violetLight, classic = true) {
        CardHeader("SteelSeries Sonar", Icons.Rounded.GraphicEq, Tokens.violetLight) {
            status?.mode?.let { Text(if (it == "stream") "Streamer" else "Classica", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.clip(RoundedCornerShape(50)).background(MaterialTheme.colorScheme.onSurface.copy(alpha = 0.06f)).padding(horizontal = 8.dp, vertical = 3.dp)) }
            IconButton(onClick = { load() }, modifier = Modifier.size(32.dp)) { Icon(Icons.Rounded.Refresh, "Aggiorna", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
        Spacer(Modifier.height(8.dp))
        val s = status
        when {
            error != null && s == null -> Text(error ?: "", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            s == null -> repeat(3) { SkeletonLine(Modifier.fillMaxWidth(0.85f).padding(vertical = 10.dp)) }
            else -> {
                val shown = if (large) sonarChannels else sonarChannels.filter { it.id in setOf("master", "gaming", "chat") }
                // Mixer channel strips side by side; they take the height the widget has.
                Row(Modifier.fillMaxWidth().weight(1f).heightIn(min = 170.dp), horizontalArrangement = Arrangement.SpaceEvenly) {
                    shown.forEach { ch ->
                        val st = s.channels[ch.id]
                        if (st == null || st.unavailable || st.volume == null) return@forEach
                        ChannelFader(ch, st.volume, st.muted, levels,
                            onVolume = { v -> exec("sonar.set_volume", "Sonar ${ch.label}", "channel" to ch.id, "level" to v) },
                            onMute = { exec("sonar.mute", "Sonar ${ch.label}", "channel" to ch.id, "mute" to !st.muted) })
                    }
                }
                if (s.source == "sonar") {
                    Spacer(Modifier.height(8.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        PresetPicker("gaming", "EQ gioco", s.presets["gaming"], Modifier.weight(1f)) { name -> exec("sonar.select_preset", "Preset $name", "channel" to "gaming", "preset" to name) }
                        if (large) PresetPicker("microphone", "EQ mic", s.presets["microphone"], Modifier.weight(1f)) { name -> exec("sonar.select_preset", "Preset $name", "channel" to "microphone", "preset" to name) }
                    }
                } else Text("SteelSeries GG non risponde: volume e mute tramite i dispositivi Windows di Sonar.", style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

@Composable
/**
 * One mixer channel strip: value on top, LED level meter beside the fader, a wave meter of the recent level, then
 * the channel icon and name and the mute toggle.
 */
private fun ChannelFader(ch: SonarChannel, volume: Int, muted: Boolean, levels: MixerLevels, onVolume: (Int) -> Unit, onMute: () -> Unit) {
    var local by remember(volume) { mutableStateOf<Float?>(null) }
    val value = local ?: (volume / 100f)
    val color = if (muted) Tokens.muted else ch.color
    // A slim mixer strip: value on top, fader with its LED meter beside it, icon, name and the mute button.
    Column(Modifier.fillMaxHeight().width(56.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        Text("${(value * 100).roundToInt()}", style = MaterialTheme.typography.labelLarge.copy(fontFamily = com.pcc.app.ui.theme.HudType.family),
            color = if (muted) MaterialTheme.colorScheme.onSurfaceVariant else readableAccent(ch.color))
        Row(Modifier.weight(1f).padding(vertical = 2.dp), verticalAlignment = Alignment.CenterVertically) {
            NeonFader(
                value = value, onValueChange = { local = it }, onValueChangeFinished = { local?.let { onVolume((it * 100).roundToInt()) } },
                label = "Volume ${ch.label}", color = ch.color, muted = muted, wide = true, modifier = Modifier.fillMaxHeight(),
            )
            MixerMeter(levels, ch.id, Tokens.ok, muted, Modifier.width(4.dp).fillMaxHeight().padding(vertical = 10.dp))
        }
        Icon(ch.icon, null, tint = color, modifier = Modifier.size(16.dp))
        Text(ch.label, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Spacer(Modifier.height(4.dp))
        val muteShape = RoundedCornerShape(10.dp)
        Box(
            Modifier.size(width = 48.dp, height = 32.dp).clip(muteShape)
                .background(if (muted) Tokens.danger.copy(alpha = 0.16f) else MaterialTheme.colorScheme.onSurface.copy(alpha = 0.05f))
                .border(1.dp, if (muted) Tokens.danger.copy(alpha = 0.5f) else MaterialTheme.colorScheme.onSurface.copy(alpha = 0.1f), muteShape)
                .clickable(role = androidx.compose.ui.semantics.Role.Button, onClick = onMute),
            contentAlignment = Alignment.Center,
        ) {
            val icon = if (ch.id == "microphone") (if (muted) Icons.Rounded.MicOff else Icons.Rounded.Mic) else (if (muted) Icons.AutoMirrored.Rounded.VolumeOff else Icons.AutoMirrored.Rounded.VolumeUp)
            Icon(icon, if (muted) "Riattiva ${ch.label}" else "Silenzia ${ch.label}", tint = if (muted) Tokens.danger else MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.size(18.dp))
        }
    }
}

/** Preset menu for one channel; the list is loaded from the PC when the menu opens. */
@Composable
private fun PresetPicker(channel: String, label: String, current: String?, modifier: Modifier, onSelect: (String) -> Unit) {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    var open by remember { mutableStateOf(false) }
    var names by remember { mutableStateOf<List<String>?>(null) }
    Box(modifier) {
        OutlinedButton(onClick = {
            open = true
            if (names == null) scope.launch {
                val r = c.engine.execute(Actions.of("sonar.list_presets", "Preset Sonar", "channel" to channel))
                names = (r.data as? JsonArray)?.mapNotNull { it.at("name").str() }.orEmpty()
            }
        }, modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(12.dp),
            border = androidx.compose.foundation.BorderStroke(1.dp, Tokens.violetLight.copy(alpha = 0.3f))) {
            Column(Modifier.weight(1f)) {
                Text(label, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                Text(current ?: "—", style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            Icon(Icons.Rounded.ExpandMore, null)
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            val list = names
            if (list == null) DropdownMenuItem(text = { Text("Caricamento…") }, onClick = {}, enabled = false)
            else if (list.isEmpty()) DropdownMenuItem(text = { Text("Nessun preset") }, onClick = {}, enabled = false)
            else list.forEach { n -> DropdownMenuItem(text = { Text(n) }, onClick = { open = false; onSelect(n) }) }
        }
    }
}

// ---------------------------------------------------------------- shortcuts (mockup row: Applicazioni, Audio, Sistema, Macro)

private data class Shortcut(val label: String, val icon: ImageVector, val color: Color, val section: String?)

private val shortcuts = listOf(
    Shortcut("Applicazioni", Icons.Rounded.Apps, Tokens.cyan, "home"),
    Shortcut("Audio", Icons.Rounded.Tune, Tokens.violet, "audio"),
    Shortcut("Sistema", Icons.Rounded.Memory, Tokens.cyan, "system"),
    Shortcut("Macro", Icons.Rounded.PlaylistPlay, Tokens.violetLight, null),
)

/** Four tiles that open a section of the workspace (or the macros). */
@Composable
internal fun ShortcutsWidget(onOpenSection: (String) -> Unit, onOpenMacros: () -> Unit, compact: Boolean = false) {
    // Narrow widget: the four tiles go 2 × 2 instead of on one row, so labels are never cut.
    androidx.compose.foundation.layout.Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterVertically)) {
      shortcuts.chunked(if (compact) 2 else 4).forEach { line ->
       Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        line.forEach { s ->
            GlassCard(Modifier.weight(1f), onClick = { if (s.section != null) onOpenSection(s.section) else onOpenMacros() }, accent = s.color.copy(alpha = 0.6f),
                contentPadding = androidx.compose.foundation.layout.PaddingValues(vertical = 14.dp, horizontal = 4.dp)) {
                Column(Modifier.fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
                    IconBadge(s.icon, s.color, size = 40.dp)
                    Spacer(Modifier.height(8.dp))
                    Text(s.label, style = MaterialTheme.typography.labelMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
        }
       }
      }
    }
}
