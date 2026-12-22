package com.pcc.app.features.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Thermostat
import androidx.compose.material.icons.rounded.Toys
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.CardHeader
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.TempBar
import com.pcc.app.ui.theme.HudType
import com.pcc.app.ui.theme.Tokens
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject

/** One row of the agent's "sensors" block (LibreHardwareMonitor): name, the hardware it belongs to, value. */
internal data class SensorRow(val name: String, val hardware: String, val kind: String, val value: Double, val extra: String = "")

internal fun JsonElement?.sensorRows(group: String): List<SensorRow> =
    (this.at("sensors", group) as? JsonArray)?.mapNotNull { e ->
        val o = e as? JsonObject ?: return@mapNotNull null
        val v = o.at("value").num() ?: return@mapNotNull null
        val extra = (o.at("extra") as? JsonArray)?.mapNotNull { x ->
            x.at("value").num()?.let { "%s %.0f°".format(x.at("name").str().orEmpty(), it) }
        }.orEmpty().joinToString(" · ")
        SensorRow(o.at("name").str().orEmpty(), o.at("hardware").str().orEmpty(), o.at("kind").str().orEmpty(), v, extra)
    }.orEmpty()

private const val LHM_DOWNLOAD = "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases"

/**
 * A part with one row is called by its own name ("RTX 3070"). An agent not updated yet sends several rows per part:
 * then the sensor is named too, so that they can be told apart.
 */
private fun SensorRow.label(all: List<SensorRow>): String {
    if (kind !in setOf("cpu", "gpu", "storage", "memory")) return name
    val part = if (kind == "storage") hardware else shortHardwareName(hardware) ?: hardware
    return if (all.count { it.hardware == hardware } > 1) "$name · $part" else part
}

/** All temperatures, hottest first, each with the cold→hot bar. */
@Composable
internal fun PcTemperaturesWidget(rows: Int) {
    val c = LocalContainer.current
    val hw by c.events.hardware.collectAsStateWithLifecycle()
    val temps = hw.sensorRows("temperatures").sortedByDescending { it.value }
    val hottest = temps.firstOrNull()?.value
    val color = when { hottest == null -> Tokens.muted; hottest >= 85 -> Tokens.danger; hottest >= 70 -> Tokens.warn; else -> Tokens.violetLight }
    GlassCard(aura = color) {
        CardHeader("Temperature PC", Icons.Rounded.Thermostat, color)
        Spacer(Modifier.height(8.dp))
        if (temps.isEmpty()) SensorsMissing(hw) else temps.take(rows).forEach { t ->
            Column(Modifier.padding(vertical = 4.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(t.label(temps), style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                    if (t.extra.isNotEmpty()) Text(t.extra, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 1, modifier = Modifier.padding(horizontal = 6.dp))
                    Text("%.0f°C".format(t.value), style = MaterialTheme.typography.labelLarge.copy(fontFamily = HudType.family),
                        color = when { t.value >= 85 -> Tokens.danger; t.value >= 70 -> Tokens.warn; else -> MaterialTheme.colorScheme.onSurface })
                }
                Spacer(Modifier.height(4.dp))
                TempBar(t.value)
            }
        }
    }
}

/** Every fan with its RPM; on wide cards also CPU/GPU power and the main voltages. */
@Composable
internal fun FansWidget(rows: Int, large: Boolean) {
    val c = LocalContainer.current
    val hw by c.events.hardware.collectAsStateWithLifecycle()
    val fans = hw.sensorRows("fans")
    val color = if (fans.isEmpty()) Tokens.muted else Tokens.cyan
    GlassCard(aura = color) {
        CardHeader("Ventole", Icons.Rounded.Toys, color)
        Spacer(Modifier.height(8.dp))
        if (fans.isEmpty() && hw.at("sensors", "status").str() != "ok") { SensorsMissing(hw); return@GlassCard }
        if (fans.isEmpty()) Text("LibreHardwareMonitor non vede ventole su questo PC.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        fans.take(rows).forEach { f ->
            Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(if (f.kind == "gpu") "Scheda video · ${f.name}" else f.name, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(if (f.value < 1) "ferma" else "%.0f RPM".format(f.value), style = MaterialTheme.typography.labelLarge.copy(fontFamily = HudType.family),
                    color = if (f.value < 1) MaterialTheme.colorScheme.onSurfaceVariant else Tokens.cyan)
            }
        }
        if (large) {
            val extra = hw.sensorRows("power").filter { it.kind == "cpu" || it.kind == "gpu" }.distinctBy { it.kind }.map { it to "W" } +
                hw.sensorRows("voltages").filter { it.name in setOf("Vcore", "CPU Core", "+12V", "+5V", "+3.3V", "+3V") }.take(3).map { it to "V" }
            if (extra.isNotEmpty()) {
                Spacer(Modifier.height(8.dp))
                Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    extra.forEach { (e, unit) ->
                        Column {
                            Text(if (unit == "W") (if (e.kind == "cpu") "CPU" else "GPU") else e.name,
                                style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
                            Text(if (unit == "W") "%.0f W".format(e.value) else "%.2f V".format(e.value),
                                style = MaterialTheme.typography.labelLarge.copy(fontFamily = HudType.family), maxLines = 1)
                        }
                    }
                }
            }
        }
    }
}

/** A short reason for a missing temperature on the small cards; the full hint is on the Temperature PC / Ventole widgets. */
internal fun shortSensorReason(hw: JsonElement?): String? = when (hw.at("sensors", "status").str()) {
    "not_running" -> "Avvia LibreHardwareMonitor sul PC"
    "web_server_off" -> "Attiva Remote Web Server in LibreHardwareMonitor"
    "auth_required" -> "Togli la password del server web di LibreHardwareMonitor"
    "ok" -> hw.at("sensors", "hint").str()?.let { "Apri LibreHardwareMonitor come amministratore" }
    null -> null
    else -> "LibreHardwareMonitor non risponde bene"
}

/** Why there are no sensors (LibreHardwareMonitor off, web server off, not administrator…) and where to get it. */
@Composable
internal fun SensorsMissing(hw: JsonElement?) {
    val uri = LocalUriHandler.current
    val hint = when {
        hw == null -> "In attesa del PC…"
        else -> hw.at("sensors", "hint").str() ?: "Aggiorna l'agent sul PC per leggere i sensori con LibreHardwareMonitor."
    }
    Text(hint, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 6, overflow = TextOverflow.Ellipsis)
    val status = hw.at("sensors", "status").str()
    if (status == "not_running" || status == null && hw != null) {
        TextButton(onClick = { runCatching { uri.openUri(LHM_DOWNLOAD) } }) { Text("Scarica LibreHardwareMonitor") }
    }
}
