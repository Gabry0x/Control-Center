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
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.parseColor
import com.pcc.core.smarthome.SmartHome
import kotlin.math.PI
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.roundToInt
import kotlin.math.sin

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
    if (picking) ColorWheelSheet("Colore scelto", selected, brightness = null, forLight = false, onDismiss = { picking = false }) { hex, _ -> picking = false; onSelect(hex) }
}

/**
 * Quick colours of a light and the free picker. Meant to sit inside a FlowRow. [selected] is null in white mode;
 * [brightness] is null when the light has none. [onColor] gets the new brightness only if the slider was moved.
 */
@Composable
fun LightSwatches(name: String, colors: List<String>, selected: String?, brightness: Int?, onColor: (String, Int?) -> Unit) {
    var picking by remember { mutableStateOf(false) }
    colors.forEach { hex ->
        Box(Modifier.size(24.dp).clip(CircleShape).background(parseColor(hex))
            .border(if (hex.equals(selected, true)) 2.dp else 0.dp, Color.White, CircleShape)
            .clickable { onColor(hex, null) }
            .semantics { contentDescription = "Colore $hex" })
    }
    CustomSwatch(selected?.takeIf { s -> colors.none { it.equals(s, true) } }, 24) { picking = true }
    if (picking) ColorWheelSheet(name, selected ?: colors.first(), brightness, forLight = true, onDismiss = { picking = false }) { hex, level ->
        picking = false; onColor(hex, level)
    }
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

/** The ready-made choices under the wheel: they move the wheel, nothing is applied yet. */
private val WHEEL_PRESETS = listOf("#FF0000" to "Rosso", "#FF7A00" to "Arancio", "#FFD400" to "Giallo", "#00FF66" to "Verde",
    "#00E5FF" to "Ciano", "#2050FF" to "Blu", "#FF2BD6" to "Rosa")

/**
 * Any colour: a wheel (hue around, intensity from the centre), a brightness slider and a preview with its code.
 * Nothing is applied until "Usa questo colore". For a light the slider is the light's own brightness ([brightness],
 * 1–100, or none); for an app colour it darkens the colour itself.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ColorWheelSheet(
    name: String, initial: String, brightness: Int?, forLight: Boolean,
    onDismiss: () -> Unit, onPick: (String, Int?) -> Unit,
) {
    val start = remember(initial) { hsvOf(initial) ?: Triple(260f, 0.7f, 1f) }
    var hue by remember { mutableStateOf(start.first) }
    var sat by remember { mutableStateOf(start.second) }
    var value by remember { mutableStateOf(if (forLight) 1f else start.third.coerceAtLeast(MIN_VALUE)) }
    var level by remember { mutableStateOf<Int?>(null) }
    // The colour in use is kept exactly, until the wheel or the slider is touched.
    var code by remember { mutableStateOf(SmartHome.rgb(initial)?.let { (r, g, b) -> SmartHome.hex(r, g, b) } ?: hexOf(Color.hsv(hue, sat, value))) }
    fun choose(h: Float, s: Float) { hue = h; sat = s; code = hexOf(Color.hsv(h, s, value)) }
    val shown = parseColor(code)

    ModalBottomSheet(onDismissRequest = onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        Column(
            Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(start = 20.dp, end = 20.dp, bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp), horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Row(
                Modifier.fillMaxWidth().border(1.dp, shown, RoundedCornerShape(20.dp)).padding(14.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(Modifier.size(44.dp).shadow(16.dp, CircleShape, clip = false, ambientColor = shown, spotColor = shown).background(shown, CircleShape))
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(name, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text("Anteprima del colore", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                Text(code, style = MaterialTheme.typography.bodySmall.copy(fontFamily = FontFamily.Monospace))
            }
            Text("Scegli il colore", style = MaterialTheme.typography.titleLarge, modifier = Modifier.fillMaxWidth())
            ColorWheel(hue, sat, shown, ::choose)
            val shownLevel = level ?: brightness
            if (!forLight) GradientSlider("Luminosità", value, MIN_VALUE, Color.hsv(hue, sat, 1f)) {
                value = it; code = hexOf(Color.hsv(hue, sat, it))
            } else if (shownLevel != null) GradientSlider("Luminosità", shownLevel / 100f, 0.01f, shown) {
                level = (it * 100).roundToInt().coerceIn(1, 100)
            }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                WHEEL_PRESETS.forEach { (hex, label) ->
                    Box(Modifier.size(40.dp).clip(CircleShape).background(parseColor(hex))
                        .clickable { hsvOf(hex)?.let { (h, s, _) -> choose(h, s) } }
                        .semantics { contentDescription = label })
                }
            }
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                OutlinedButton(onClick = onDismiss, modifier = Modifier.weight(1f).height(48.dp)) { Text("Annulla") }
                // A light takes hue and intensity at full value: how bright it is comes from the slider.
                Button(onClick = { onPick(if (forLight) hexOf(Color.hsv(hue, sat, 1f)) else code, level) },
                    modifier = Modifier.weight(2f).height(48.dp)) { Text("Usa questo colore", maxLines = 1) }
            }
        }
    }
}

/** Takes the finger as soon as it lands and keeps it, so neither the sheet nor the list moves while choosing. */
private fun Modifier.pick(onPick: (Offset, IntSize) -> Unit): Modifier = pointerInput(Unit) {
    awaitEachGesture {
        val down = awaitFirstDown()
        down.consume()
        onPick(down.position, size)
        drag(down.id) { it.consume(); onPick(it.position, size) }
    }
}

@Composable
private fun ColorWheel(hue: Float, sat: Float, shown: Color, onChange: (Float, Float) -> Unit) {
    val change by rememberUpdatedState(onChange)
    Canvas(
        Modifier.size(260.dp).semantics { contentDescription = "Ruota dei colori" }
            .pick { p, size ->
                val dx = p.x - size.width / 2f
                val dy = p.y - size.height / 2f
                val hueAt = ((atan2(dy, dx) * 180f / PI.toFloat()) + 360f) % 360f
                change(hueAt, (hypot(dx, dy) / (size.width / 2f)).coerceAtMost(1f))
            },
    ) {
        val radius = size.minDimension / 2f
        drawCircle(Brush.sweepGradient(HUES, center), radius)
        drawCircle(Brush.radialGradient(listOf(Color.White, Color.Transparent), center, radius), radius)
        val angle = hue * PI.toFloat() / 180f
        val at = center + Offset(cos(angle), sin(angle)) * (sat * radius)
        drawCircle(shown, 13.dp.toPx(), at)
        drawCircle(Color.Black.copy(alpha = 0.4f), 15.dp.toPx(), at, style = Stroke(1.dp.toPx()))
        drawCircle(Color.White, 13.dp.toPx(), at, style = Stroke(4.dp.toPx()))
    }
}

/** A slider whose track goes from black to [color]. [value] is [min]–1. */
@Composable
private fun GradientSlider(label: String, value: Float, min: Float, color: Color, onChange: (Float) -> Unit) {
    val change by rememberUpdatedState(onChange)
    Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(label, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Canvas(
            Modifier.fillMaxWidth().height(30.dp)
                .semantics {
                    contentDescription = "$label del colore"
                    progressBarRangeInfo = ProgressBarRangeInfo(value, min..1f)
                    setProgress { change(it.coerceIn(min, 1f)); true }
                }
                .pick { p, size ->
                    val r = size.height / 2f
                    val x = ((p.x - r) / (size.width - 2 * r)).coerceIn(0f, 1f)
                    change(min + x * (1f - min))
                },
        ) {
            val r = size.height / 2f
            drawRoundRect(Brush.horizontalGradient(listOf(Color.Black, color)), cornerRadius = CornerRadius(r, r))
            val x = r + (value - min) / (1f - min) * (size.width - 2 * r)
            drawCircle(Color.White, r - 2.dp.toPx(), Offset(x, r), style = Stroke(4.dp.toPx()))
        }
    }
}

private fun hexOf(c: Color): String = c.toArgb().let { SmartHome.hex(it shr 16 and 0xFF, it shr 8 and 0xFF, it and 0xFF) }

/** "#RRGGBB" → hue 0–360, saturation and value 0–1, or null. */
private fun hsvOf(hex: String): Triple<Float, Float, Float>? {
    val (r, g, b) = SmartHome.rgb(hex) ?: return null
    val max = maxOf(r, g, b); val min = minOf(r, g, b)
    return Triple(SmartHome.hueOf(hex) ?: 0f, if (max == 0) 0f else (max - min) / max.toFloat(), max / 255f)
}
