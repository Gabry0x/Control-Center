package com.pcc.app.ui.components

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.drag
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
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.parseColor
import com.pcc.core.smarthome.SmartHome

/** The ready-made colours, plus a last circle that opens the free picker. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun ColorPicker(selected: String, onSelect: (String) -> Unit) {
    var picking by remember { mutableStateOf(false) }
    val custom = selected.takeIf { s -> PALETTE.none { it.equals(s, true) } }
    FlowRow {
        PALETTE.forEach { hex ->
            Box(
                Modifier.padding(4.dp).size(32.dp).background(parseColor(hex), CircleShape)
                    .border(if (hex.equals(selected, true)) 3.dp else 0.dp, MaterialTheme.colorScheme.onSurface, CircleShape)
                    .clickable { onSelect(hex) },
            )
        }
        CustomSwatch(custom, 32, Modifier.padding(4.dp)) { picking = true }
    }
    if (picking) CustomColorDialog(selected, forLight = false, onDismiss = { picking = false }) { picking = false; onSelect(it) }
}

/** Quick colours of a light and the free picker. Meant to sit inside a FlowRow. [selected] is null in white mode. */
@Composable
fun LightSwatches(colors: List<String>, selected: String?, onColor: (String) -> Unit) {
    var picking by remember { mutableStateOf(false) }
    colors.forEach { hex ->
        Box(Modifier.size(24.dp).clip(CircleShape).background(parseColor(hex))
            .border(if (hex.equals(selected, true)) 2.dp else 0.dp, Color.White, CircleShape)
            .clickable { onColor(hex) }
            .semantics { contentDescription = "Colore $hex" })
    }
    CustomSwatch(selected?.takeIf { s -> colors.none { it.equals(s, true) } }, 24) { picking = true }
    if (picking) CustomColorDialog(selected ?: colors.first(), forLight = true, onDismiss = { picking = false }) { picking = false; onColor(it) }
}

/** A rainbow ring with a "+", or the custom colour in use inside the same ring. */
@Composable
private fun CustomSwatch(current: String?, sizeDp: Int, modifier: Modifier = Modifier, onClick: () -> Unit) {
    Box(
        modifier.size(sizeDp.dp).clip(CircleShape).background(Brush.sweepGradient(HUES))
            .clickable(onClick = onClick).semantics { contentDescription = "Scegli un altro colore" },
        contentAlignment = Alignment.Center,
    ) {
        Box(
            Modifier.size((sizeDp - 7).dp).background(current?.let { parseColor(it) } ?: MaterialTheme.colorScheme.surface, CircleShape),
            contentAlignment = Alignment.Center,
        ) { if (current == null) Icon(Icons.Rounded.Add, null, Modifier.size((sizeDp / 2).dp), tint = MaterialTheme.colorScheme.onSurface) }
    }
}

private val HUES = listOf(0f, 60f, 120f, 180f, 240f, 300f, 360f).map { Color.hsv(it % 360f, 1f, 1f) }

/** Below this an app colour would be unreadable on the dark theme. Lights have their own brightness slider. */
private const val MIN_VALUE = 0.35f

/**
 * Any colour: a square (hue left to right, intensity bottom to top), a brightness slider for app colours and the
 * "#RRGGBB" code. Nothing is applied until "Usa questo colore".
 */
@Composable
fun CustomColorDialog(initial: String, forLight: Boolean, onDismiss: () -> Unit, onPick: (String) -> Unit) {
    val start = remember(initial) { hsvOf(initial) ?: Triple(260f, 0.7f, 1f) }
    var hue by remember { mutableStateOf(start.first) }
    var sat by remember { mutableStateOf(start.second) }
    var value by remember { mutableStateOf(if (forLight) 1f else start.third.coerceAtLeast(MIN_VALUE)) }
    // Typed or initial code is kept exactly, until the square or the slider is touched.
    var code by remember { mutableStateOf(SmartHome.rgb(initial)?.let { (r, g, b) -> SmartHome.hex(r, g, b) } ?: hexOf(Color.hsv(hue, sat, value))) }
    fun fromControls() { code = hexOf(Color.hsv(hue, sat, value)) }
    val valid = SmartHome.rgb(code) != null

    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Scegli il colore") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                ColorSquare(hue, sat, value) { h, s -> hue = h; sat = s; fromControls() }
                if (!forLight) Column {
                    Text("Luminosità", style = MaterialTheme.typography.labelSmall)
                    Slider(value, { value = it; fromControls() }, valueRange = MIN_VALUE..1f,
                        modifier = Modifier.semantics { contentDescription = "Luminosità del colore" })
                }
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Box(Modifier.size(48.dp).background(if (valid) parseColor(code) else Color.Transparent, CircleShape)
                        .border(1.dp, MaterialTheme.colorScheme.outline, CircleShape))
                    Spacer(Modifier.width(12.dp))
                    OutlinedTextField(code, { typed ->
                        code = "#" + typed.uppercase().filter { it in "0123456789ABCDEF" }.take(6)
                        hsvOf(code)?.let { (h, s, v) -> hue = h; sat = s; value = if (forLight) 1f else v.coerceAtLeast(MIN_VALUE) }
                    }, label = { Text("Codice") }, singleLine = true, isError = !valid, modifier = Modifier.fillMaxWidth())
                }
            }
        },
        // A light takes hue and intensity; a typed dark code is sent at full brightness, which has its own slider.
        confirmButton = { TextButton(enabled = valid, onClick = { onPick(if (forLight) hexOf(Color.hsv(hue, sat, 1f)) else code) }) { Text("Usa questo colore") } },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Annulla") } },
    )
}

@Composable
private fun ColorSquare(hue: Float, sat: Float, value: Float, onChange: (Float, Float) -> Unit) {
    val change by rememberUpdatedState(onChange)
    Canvas(
        Modifier.fillMaxWidth().height(180.dp).clip(RoundedCornerShape(12.dp))
            .semantics { contentDescription = "Tonalità e intensità" }
            .pointerInput(Unit) {
                awaitEachGesture {
                    fun pick(p: Offset) = change((p.x / size.width).coerceIn(0f, 1f) * 359.9f, 1f - (p.y / size.height).coerceIn(0f, 1f))
                    val down = awaitFirstDown()
                    down.consume()
                    pick(down.position)
                    // Consumed, so the dialog does not scroll while the finger picks.
                    drag(down.id) { it.consume(); pick(it.position) }
                }
            },
    ) {
        drawRect(Brush.horizontalGradient(HUES.map { lerpValue(it, value) }))
        drawRect(Brush.verticalGradient(listOf(Color.Transparent, Color(value, value, value))))
        val at = Offset(hue / 360f * size.width, (1f - sat) * size.height)
        drawCircle(Color.Black.copy(alpha = 0.6f), 11.dp.toPx(), at, style = Stroke(4.dp.toPx()))
        drawCircle(Color.White, 11.dp.toPx(), at, style = Stroke(2.dp.toPx()))
    }
}

private fun lerpValue(c: Color, value: Float) = Color(c.red * value, c.green * value, c.blue * value)

private fun hexOf(c: Color): String = c.toArgb().let { SmartHome.hex(it shr 16 and 0xFF, it shr 8 and 0xFF, it and 0xFF) }

/** "#RRGGBB" → hue 0–360, saturation and value 0–1, or null. */
private fun hsvOf(hex: String): Triple<Float, Float, Float>? {
    val (r, g, b) = SmartHome.rgb(hex) ?: return null
    val max = maxOf(r, g, b); val min = minOf(r, g, b)
    return Triple(SmartHome.hueOf(hex) ?: 0f, if (max == 0) 0f else (max - min) / max.toFloat(), max / 255f)
}
