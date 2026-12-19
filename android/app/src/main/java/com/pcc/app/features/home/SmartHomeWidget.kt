package com.pcc.app.features.home

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Lightbulb
import androidx.compose.material.icons.rounded.Power
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.SettingsRemote
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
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
import com.pcc.app.ui.components.NeonSlider
import com.pcc.app.ui.components.SkeletonLine
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.model.Actions
import com.pcc.core.smarthome.SmartDevice
import com.pcc.core.smarthome.SmartDeviceState
import com.pcc.core.smarthome.SmartHome
import com.pcc.core.smarthome.SmartSetup
import kotlinx.coroutines.launch

/** Quick colours offered on lights (the full list of the agent is any #RRGGBB). */
private val QUICK_COLORS = listOf("#FF0000", "#FF7A00", "#FFD400", "#00FF66", "#00E5FF", "#2050FF", "#8555F2", "#FF2BD6")
private val WHITES = listOf(2700 to "Caldo", 4000 to "Neutro", 6500 to "Freddo")

private fun parseHex(hex: String?): Color? = SmartHome.rgb(hex)?.let { (r, g, b) -> Color(r, g, b) }

/** What the widget shows: devices of the PC merged with this phone's own Smart Life login. */
private class SmartData(val devices: List<SmartDevice>?, val cloud: List<SmartDevice>?, val error: String?, val phoneLinked: Boolean, val pcConnected: Boolean, val load: () -> Unit)

/**
 * Loads the devices with their state: from the PC through the `smarthome.devices` action and, when this phone is
 * linked to Smart Life, straight from the Smart Life cloud (works with the PC off or away from home). No polling.
 */
@Composable
private fun rememberSmartDevices(): SmartData {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val pcActions by c.engine.remoteDescriptors.collectAsStateWithLifecycle()
    val phoneLinked by c.smartLife.linked.collectAsStateWithLifecycle()
    val known = pcActions.any { it.type == "smarthome.devices" }
    val connected = connection == ConnectionState.CONNECTED
    var pcDevices by remember { mutableStateOf<List<SmartDevice>?>(null) }
    var cloudDevices by remember { mutableStateOf<List<SmartDevice>?>(null) }
    var pcError by remember { mutableStateOf<String?>(null) }
    var cloudError by remember { mutableStateOf<String?>(null) }
    val load: () -> Unit = {
        if (connected && known) scope.launch {
            val r = c.engine.execute(Actions.of("smarthome.devices", "Dispositivi smart", "state" to true))
            if (r.isSuccess) { pcDevices = SmartHome.parseDevices(r.data); pcError = null }
            else pcError = r.message.ifBlank { "Casa smart non disponibile" }
        }
        if (c.smartLife.linked.value) scope.launch {
            try { cloudDevices = c.smartLife.cloud.devices(); cloudError = null }
            catch (e: kotlinx.coroutines.CancellationException) { throw e }
            catch (e: Exception) { cloudError = e.message ?: "Smart Life non risponde" }
        }
    }
    LaunchedEffect(connected, known, phoneLinked) {
        if (!phoneLinked) cloudDevices = null
        load()
    }
    LaunchedEffect(connection, known) { if (connected && !known && pcActions.isNotEmpty()) pcError = "Aggiorna l'agent sul PC per usare la casa smart" }
    val error = when {
        cloudError != null && (pcDevices == null || !connected) -> cloudError
        connected -> pcError
        phoneLinked -> null
        else -> "Il PC non è collegato. Collega Smart Life su questo telefono per comandare luci e prese anche senza PC."
    }
    return SmartData(SmartHome.merge(if (connected) pcDevices else null, cloudDevices), cloudDevices, error, phoneLinked, connected, load)
}

/**
 * Lights and plugs: on/off, brightness, quick colours and whites. Changes are sent as actions (so they also work
 * from buttons, macros and the AI) and the list is refreshed after each one.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun SmartHomeWidget(large: Boolean, onManage: () -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    val data = rememberSmartDevices()
    val devices = data.devices
    val error = data.error
    val load = data.load
    // Optimistic state while an action runs, so switches and sliders don't jump back.
    var pending by remember { mutableStateOf<Map<String, SmartDeviceState>>(emptyMap()) }

    fun exec(device: SmartDevice, type: String, label: String, optimistic: SmartDeviceState?, vararg params: Pair<String, Any?>) = scope.launch {
        if (optimistic != null) pending = pending + (device.id to optimistic)
        val cloudId = SmartHome.cloudId(device, data.cloud)
        if (cloudId != null) {
            // Smart Life straight from the phone: no PC needed.
            try {
                val p = params.toMap()
                when (type) {
                    "smarthome.power" -> c.smartLife.cloud.setPower(cloudId, p["on"] as Boolean)
                    "smarthome.brightness" -> c.smartLife.cloud.setBrightness(cloudId, p["level"] as Int)
                    "smarthome.color" -> c.smartLife.cloud.setColor(cloudId, p["color"] as String)
                    "smarthome.color_temp" -> c.smartLife.cloud.setColorTemp(cloudId, p["kelvin"] as Int)
                }
                kotlinx.coroutines.delay(800) // the cloud reports the new values a moment later
            } catch (e: kotlinx.coroutines.CancellationException) { throw e }
            catch (e: Exception) { snackbar.showSnackbar(e.message ?: "Operazione non riuscita") }
        } else {
            val r = c.engine.execute(Actions.of(type, label, "device" to device.id, *params))
            if (!r.isSuccess) snackbar.showSnackbar(SmartSetup.explain(r.message.ifBlank { "Operazione non riuscita" }))
        }
        load()
        pending = pending - device.id
    }

    GlassCard(tint = Tokens.cyan) {
        CardHeader("Casa smart", Icons.Rounded.Lightbulb, Tokens.cyan) {
            IconButton(onClick = load, modifier = Modifier.size(32.dp)) { Icon(Icons.Rounded.Refresh, "Aggiorna", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
            IconButton(onClick = onManage, modifier = Modifier.size(32.dp)) { Icon(Icons.Rounded.Tune, "Gestisci dispositivi", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
        Spacer(Modifier.height(8.dp))
        val list = devices?.filter { it.kind != SmartHome.REMOTE }
        when {
            list == null && error != null -> Text(error, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            list == null -> repeat(3) { SkeletonLine(Modifier.fillMaxWidth(0.85f).padding(vertical = 10.dp)) }
            list.isEmpty() -> EmptySmartHome("Nessuna luce o presa. Cercale in rete o aggiungile a mano.", onManage)
            else -> Column(Modifier.weight(1f, fill = false).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                if (!data.phoneLinked && list.any { it.provider == "tuya" && it.state?.online != true }) Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("Collega Smart Life su questo telefono: funziona anche fuori casa e col PC spento.",
                        style = MaterialTheme.typography.labelSmall, color = Tokens.warn, modifier = Modifier.weight(1f))
                    TextButton(onClick = onManage) { Text("Collega") }
                }
                list.forEach { d ->
                    val s = pending[d.id] ?: d.state
                    DeviceTile(d, s, large,
                        onPower = { on -> exec(d, "smarthome.power", "${d.name} ${if (on) "on" else "off"}", s?.copy(on = on), "on" to on) },
                        onBrightness = { v -> exec(d, "smarthome.brightness", "${d.name} $v%", s?.copy(brightness = v, on = true), "level" to v) },
                        onColor = { hex -> exec(d, "smarthome.color", "${d.name} $hex", s?.copy(color = hex, mode = "color", on = true), "color" to hex) },
                        onWhite = { k -> exec(d, "smarthome.color_temp", "${d.name} $k K", s?.copy(colorTemp = k, mode = "white", on = true), "kelvin" to k) })
                }
            }
        }
    }
}

@Composable
private fun EmptySmartHome(text: String, onManage: () -> Unit) {
    Column {
        Text(text, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        TextButton(onClick = onManage) { Text("Configura casa smart") }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun DeviceTile(d: SmartDevice, s: SmartDeviceState?, large: Boolean, onPower: (Boolean) -> Unit, onBrightness: (Int) -> Unit, onColor: (String) -> Unit, onWhite: (Int) -> Unit) {
    val online = s?.online == true
    val on = s?.on == true && online
    val lightColor = if (s?.mode == "white") Color(0xFFFFE2B0) else parseHex(s?.color) ?: Tokens.cyan
    val accent = if (on) lightColor else Tokens.muted
    var expanded by remember { mutableStateOf(false) }
    val shape = RoundedCornerShape(12.dp)
    Column(
        Modifier.fillMaxWidth().clip(shape)
            .background(MaterialTheme.colorScheme.surfaceVariant.copy(alpha = if (on) 0.35f else 0.2f))
            .border(1.dp, accent.copy(alpha = if (on) 0.6f else 0.2f), shape)
            .padding(horizontal = 10.dp, vertical = 6.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            // A lit device glows in its own colour.
            Box(Modifier.size(34.dp).then(if (on) Modifier.shadow(10.dp, CircleShape, clip = false, ambientColor = lightColor, spotColor = lightColor) else Modifier)
                .clip(CircleShape).background(accent.copy(alpha = if (on) 0.24f else 0.12f)), contentAlignment = Alignment.Center) {
                Icon(if (d.kind == SmartHome.PLUG) Icons.Rounded.Power else Icons.Rounded.Lightbulb, null, tint = accent, modifier = Modifier.size(18.dp))
            }
            Spacer(Modifier.width(10.dp))
            Column(Modifier.weight(1f).clickable(enabled = online && d.kind == SmartHome.LIGHT) { expanded = !expanded }) {
                Text(d.name, style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                val sub = when {
                    s == null -> "…"
                    !online -> s.error ?: "Non raggiungibile"
                    !on -> listOfNotNull(d.room, "Spento").joinToString(" · ")
                    else -> listOfNotNull(d.room, s.brightness?.let { "$it%" }, s.colorTemp?.takeIf { s.mode == "white" }?.let { "$it K" }).joinToString(" · ").ifEmpty { "Acceso" }
                }
                Text(sub, style = MaterialTheme.typography.labelSmall, color = if (!online && s != null) Tokens.warn else MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            Switch(checked = on, onCheckedChange = onPower, enabled = online && s?.can(SmartHome.POWER) == true,
                colors = SwitchDefaults.colors(checkedTrackColor = lightColor.copy(alpha = 0.6f), checkedThumbColor = Color.White),
                modifier = Modifier.semantics { contentDescription = "${d.name} ${if (on) "acceso" else "spento"}" })
        }
        if (s != null && online && on && s.can(SmartHome.BRIGHTNESS)) {
            var local by remember(s.brightness) { mutableStateOf<Float?>(null) }
            NeonSlider(
                value = local ?: ((s.brightness ?: 100) / 100f), onValueChange = { local = it.coerceIn(0.01f, 1f) },
                onValueChangeFinished = { local?.let { onBrightness((it * 100).toInt().coerceIn(1, 100)) } },
                label = "Luminosità ${d.name}", colors = listOf(lightColor.copy(alpha = 0.5f), lightColor),
                modifier = Modifier.fillMaxWidth().height(28.dp).padding(vertical = 4.dp),
            )
        }
        if (s != null && online && (expanded || large) && d.kind == SmartHome.LIGHT && (s.can(SmartHome.COLOR) || s.can(SmartHome.COLOR_TEMP))) {
            FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.padding(top = 2.dp, bottom = 4.dp)) {
                if (s.can(SmartHome.COLOR)) QUICK_COLORS.forEach { hex ->
                    val selected = s.mode == "color" && s.color.equals(hex, ignoreCase = true)
                    Box(Modifier.size(24.dp).clip(CircleShape).background(parseHex(hex)!!)
                        .border(if (selected) 2.dp else 0.dp, Color.White, CircleShape)
                        .clickable { onColor(hex) }
                        .semantics { contentDescription = "Colore $hex" })
                }
                if (s.can(SmartHome.COLOR_TEMP)) WHITES.forEach { (k, label) ->
                    FilterChip(selected = s.mode == "white" && s.colorTemp?.let { kotlin.math.abs(it - k) < 400 } == true, onClick = { onWhite(k) },
                        label = { Text(label, style = MaterialTheme.typography.labelSmall) }, modifier = Modifier.height(28.dp))
                }
            }
        }
    }
}

/** Broadlink remotes: one button per learned key; with several remotes, chips choose which one. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun RemoteWidget(onManage: () -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    val data = rememberSmartDevices()
    val devices = data.devices
    val error = data.error
    val load = data.load
    val remotes = devices?.filter { it.kind == SmartHome.REMOTE }.orEmpty()
    var selected by remember { mutableStateOf<String?>(null) }
    val remote = remotes.firstOrNull { it.id == selected } ?: remotes.firstOrNull()

    GlassCard(tint = Tokens.violetLight) {
        CardHeader(remote?.name ?: "Telecomando", Icons.Rounded.SettingsRemote, Tokens.violetLight) {
            IconButton(onClick = load, modifier = Modifier.size(32.dp)) { Icon(Icons.Rounded.Refresh, "Aggiorna", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
            IconButton(onClick = onManage, modifier = Modifier.size(32.dp)) { Icon(Icons.Rounded.Tune, "Gestisci telecomandi", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
        Spacer(Modifier.height(8.dp))
        when {
            devices == null && error != null -> Text(error, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            devices == null -> repeat(2) { SkeletonLine(Modifier.fillMaxWidth(0.8f).padding(vertical = 10.dp)) }
            remote == null && !data.pcConnected -> Text("I telecomandi Broadlink passano dal PC: accendilo o collegalo per usarli.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            remote == null -> EmptySmartHome("Nessun Broadlink. Cercalo in rete dalla gestione casa smart.", onManage)
            else -> Column(Modifier.weight(1f, fill = false).verticalScroll(rememberScrollState())) {
                if (remotes.size > 1) FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    remotes.forEach { r -> FilterChip(selected = r.id == remote.id, onClick = { selected = r.id }, label = { Text(r.name) }) }
                }
                if (remote.state?.online == false) Text(remote.state?.error ?: "Non raggiungibile", style = MaterialTheme.typography.labelSmall, color = Tokens.warn)
                if (remote.buttons.isEmpty()) EmptySmartHome("Nessun tasto: imparali dal telecomando originale.", onManage)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    remote.buttons.forEach { b ->
                        OutlinedButton(onClick = {
                            scope.launch {
                                val r = c.engine.execute(Actions.of("smarthome.remote_send", "${remote.name}: ${b.name}", "device" to remote.id, "button" to b.name))
                                if (!r.isSuccess) snackbar.showSnackbar(r.message.ifBlank { "Invio non riuscito" })
                            }
                        }) { Text(b.name, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                    }
                }
            }
        }
    }
}
