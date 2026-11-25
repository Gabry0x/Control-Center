package com.pcc.app.features.home

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.MyLocation
import androidx.compose.material.icons.rounded.Public
import androidx.compose.material.icons.rounded.Refresh
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.foundation.Canvas
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.drawscope.rotate
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.flowingEdge
import com.pcc.app.ui.components.rememberHudClock
import com.pcc.app.ui.components.rememberMinuteClock
import com.pcc.app.ui.theme.Palette
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.geo.CountryShape
import com.pcc.core.geo.GeoPolicy
import com.pcc.core.geo.MapProjection
import kotlinx.coroutines.delay
import java.time.ZoneId
import java.time.ZonedDateTime
import java.time.format.DateTimeFormatter
import java.time.format.TextStyle
import java.util.Locale

/** Where the place on the map comes from, as shown to the user. */
enum class MapStatus(val label: String) {
    LIVE("Posizione rilevata"),
    LAST_KNOWN("Ultima posizione nota"),
    MANUAL("Impostata manualmente"),
    ESTIMATED("Paese stimato"),
    LOCATING("Ricerca posizione…"),
    NONE("Posizione non disponibile"),
}

/** Everything the map card shows; built by the app from the saved position, the manual country and the locator state. */
data class MapViewState(
    val countryCode: String? = null,
    val countryName: String? = null,
    val region: String? = null,
    val city: String? = null,
    val latitude: Double? = null,
    val longitude: Double? = null,
    val status: MapStatus = MapStatus.NONE,
    /** Second line under the status: age of the fix, accuracy, or why it failed. */
    val detail: String? = null,
)

private fun MapStatus.color() = when (this) {
    MapStatus.LIVE -> Tokens.cyan
    MapStatus.LOCATING -> Tokens.cyanLight
    MapStatus.LAST_KNOWN -> Tokens.warn
    MapStatus.MANUAL -> Tokens.violetLight
    MapStatus.ESTIMATED -> Tokens.warn
    MapStatus.NONE -> Tokens.muted
}

/**
 * The holographic map widget: the outline of the country, glowing, with a wireframe mesh, contour lines, a slow
 * scan line and the current position. [large] puts the details on a side panel; otherwise they float over the map.
 * [onAutomatic] is shown while the country is set by hand, [onGrant] while the location permission is missing.
 */
@Composable
fun HoloMapCard(
    state: MapViewState,
    shape: CountryShape?,
    large: Boolean,
    onRefresh: () -> Unit,
    onChooseCountry: () -> Unit,
    onAutomatic: (() -> Unit)?,
    onGrant: (() -> Unit)?,
    modifier: Modifier = Modifier,
) {
    val clock = rememberHudClock()
    val title = state.countryName ?: "Nessun paese"
    GlassCard(modifier.flowingEdge(clock), neonBorder = true, glow = Tokens.violet, contentPadding = PaddingValues(14.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                HudLabel("Mappa olografica // " + (state.countryCode ?: "—"), color = Tokens.cyan)
                Text(title, style = MaterialTheme.typography.titleLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            StatusChip(state.status)
        }
        Spacer(Modifier.height(8.dp))
        if (large) {
            Row(Modifier.fillMaxWidth().weight(1f)) {
                HoloMap(shape, state.latitude, state.longitude, clock, Modifier.weight(1.7f).fillMaxHeight())
                Spacer(Modifier.width(12.dp))
                MapDetails(state, onRefresh, onChooseCountry, onAutomatic, onGrant, Modifier.weight(1f).fillMaxHeight())
            }
        } else {
            Box(Modifier.fillMaxWidth().weight(1f).heightIn(min = 120.dp)) {
                HoloMap(shape, state.latitude, state.longitude, clock, Modifier.fillMaxSize())
                Row(Modifier.align(Alignment.TopEnd)) {
                    if (onGrant != null) MapIcon(Icons.Rounded.MyLocation, "Consenti la posizione", onGrant)
                    else if (onAutomatic == null) MapIcon(Icons.Rounded.Refresh, "Aggiorna la posizione", onRefresh)
                    MapIcon(Icons.Rounded.Public, "Scegli il paese", onChooseCountry)
                }
                CompactDetails(state, onAutomatic, Modifier.align(Alignment.BottomStart))
            }
        }
    }
}

@Composable
private fun StatusChip(status: MapStatus) {
    val color = status.color()
    Row(
        Modifier.clip(CircleShape).background(color.copy(alpha = 0.12f)).border(1.dp, color.copy(alpha = 0.5f), CircleShape)
            .padding(horizontal = 10.dp, vertical = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (status == MapStatus.LOCATING) CircularProgressIndicator(Modifier.size(10.dp), color = color, strokeWidth = 1.5.dp)
        else Box(Modifier.size(7.dp).clip(CircleShape).background(color))
        Spacer(Modifier.width(6.dp))
        Text(status.label, style = MaterialTheme.typography.labelMedium, color = color, maxLines = 1)
    }
}

@Composable
private fun MapIcon(icon: androidx.compose.ui.graphics.vector.ImageVector, label: String, onClick: () -> Unit) {
    IconButton(onClick = onClick, modifier = Modifier.size(36.dp)) {
        Box(Modifier.size(30.dp).clip(CircleShape).background(Palette.Background.copy(alpha = 0.7f)).border(1.dp, Tokens.cyan.copy(alpha = 0.5f), CircleShape),
            contentAlignment = Alignment.Center) { Icon(icon, label, tint = Tokens.cyan, modifier = Modifier.size(17.dp)) }
    }
}

/** Place and local time between HUD dividers; on a large card, with the actions underneath. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun MapDetails(state: MapViewState, onRefresh: () -> Unit, onChooseCountry: () -> Unit, onAutomatic: (() -> Unit)?, onGrant: (() -> Unit)?, modifier: Modifier) {
    Column(modifier, verticalArrangement = Arrangement.spacedBy(10.dp)) {
        val place = listOfNotNull(state.city, state.region).distinct().joinToString(", ").ifBlank { null }
        DetailBlock("Luogo", place ?: state.countryName ?: "—")
        HudDivider()
        LocalTime(Modifier)
        HudDivider()
        state.detail?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 3, overflow = TextOverflow.Ellipsis) }
        Spacer(Modifier.weight(1f))
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            if (onGrant != null) SmallAction("Consenti posizione", Icons.Rounded.MyLocation, onGrant)
            else if (onAutomatic == null) SmallAction("Aggiorna", Icons.Rounded.Refresh, onRefresh)
            if (onAutomatic != null) SmallAction("Automatico", Icons.Rounded.MyLocation, onAutomatic)
            SmallAction("Scegli paese", Icons.Rounded.Public, onChooseCountry)
        }
    }
}

@Composable
private fun DetailBlock(label: String, value: String) {
    Column {
        HudLabel(label)
        Text(value, style = MaterialTheme.typography.titleSmall, maxLines = 2, overflow = TextOverflow.Ellipsis)
    }
}

@Composable
private fun SmallAction(label: String, icon: androidx.compose.ui.graphics.vector.ImageVector, onClick: () -> Unit) {
    OutlinedButton(onClick = onClick, contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp), modifier = Modifier.height(34.dp)) {
        Icon(icon, null, Modifier.size(16.dp), tint = Tokens.cyan)
        Spacer(Modifier.width(6.dp))
        Text(label, style = MaterialTheme.typography.labelMedium, maxLines = 1)
    }
}

/** Small card's details: a translucent strip over the bottom of the map. */
@Composable
private fun CompactDetails(state: MapViewState, onAutomatic: (() -> Unit)?, modifier: Modifier) {
    Column(
        modifier.clip(RoundedCornerShape(Tokens.radiusS)).background(Palette.Background.copy(alpha = 0.72f))
            .border(1.dp, Tokens.cyan.copy(alpha = 0.3f), RoundedCornerShape(Tokens.radiusS)).padding(horizontal = 10.dp, vertical = 6.dp),
    ) {
        val place = listOfNotNull(state.city, state.region).distinct().joinToString(", ").ifBlank { null }
        if (place != null) Text(place, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
        LocalTime(Modifier, compact = true)
        if (onAutomatic != null) Text("Torna alla posizione automatica", style = MaterialTheme.typography.labelMedium, color = Tokens.violetLight,
            modifier = Modifier.clickable(onClick = onAutomatic).padding(vertical = 2.dp))
        else state.detail?.let { Text(it, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis) }
    }
}

/** The phone's local time, refreshed on the minute (one recomposition a minute). */
@Composable
private fun LocalTime(modifier: Modifier, compact: Boolean = false) {
    val now by rememberMinuteClock()
    val zone = ZoneId.systemDefault()
    val time = now.format(DateTimeFormatter.ofPattern("HH:mm"))
    val zoneName = zone.getDisplayName(TextStyle.SHORT, Locale.ITALIAN)
    if (compact) Text("Ora locale $time · $zoneName", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = modifier, maxLines = 1)
    else Column(modifier) {
        HudLabel("Ora locale")
        Row(verticalAlignment = Alignment.Bottom) {
            Text(time, style = MaterialTheme.typography.headlineSmall, color = Tokens.cyan)
            Spacer(Modifier.width(6.dp))
            Text(zoneName, style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(bottom = 3.dp))
        }
    }
}

/**
 * The map drawing. Geometry (outline, mesh, contour lines, grid) is built once per size and country; each tick
 * of [clock] only redraws the scan line and the position pulse.
 */
@Composable
fun HoloMap(shape: CountryShape?, latitude: Double?, longitude: Double?, clock: State<Long>, modifier: Modifier = Modifier) {
    Box(modifier.clipToBounds().semantics { contentDescription = "Mappa di " + (shape?.iso?.let(GeoPolicy::countryName) ?: "nessun paese") }
        .drawWithCache {
            val grid = gridPath(size, 22.dp.toPx())
            val hair = Stroke(1f)
            if (shape == null) {
                val c = Offset(size.width / 2, size.height / 2)
                val r = size.minDimension * 0.42f
                return@drawWithCache onDrawBehind {
                    drawPath(grid, Tokens.cyan.copy(alpha = 0.06f), style = hair)
                    for (k in 1..4) drawCircle(Tokens.cyan.copy(alpha = 0.10f + 0.03f * k), r * k / 4, c, style = hair)
                    drawLine(Tokens.cyan.copy(alpha = 0.15f), c - Offset(r, 0f), c + Offset(r, 0f))
                    drawLine(Tokens.cyan.copy(alpha = 0.15f), c - Offset(0f, r), c + Offset(0f, r))
                    val t = clock.value
                    if (t > 0) {
                        val a = (t % 4000) / 4000f * 360f
                        rotate(a, c) { drawArc(Brush.sweepGradient(0f to Color.Transparent, 0.89f to Color.Transparent, 1f to Tokens.cyan.copy(alpha = 0.3f), center = c), -40f, 40f, true, c - Offset(r, r), Size(r * 2, r * 2)) }
                    }
                }
            }
            val view = shape.focus.expanded(0.05f)
            val proj = MapProjection(view, size.width, size.height, 10.dp.toPx())
            val rings = shape.ringsIn(view.expanded(0.6f))
            var minX = Float.MAX_VALUE; var minY = Float.MAX_VALUE; var maxX = -Float.MAX_VALUE; var maxY = -Float.MAX_VALUE
            fun outline(k: Float, cx: Float, cy: Float) = Path().apply {
                rings.forEach { r ->
                    for (i in r.indices step 2) {
                        val x = cx + (proj.x(r[i]) - cx) * k; val y = cy + (proj.y(r[i + 1]) - cy) * k
                        if (i == 0) moveTo(x, y) else lineTo(x, y)
                    }
                    close()
                }
            }
            val path = outline(1f, 0f, 0f)
            rings.forEach { r -> for (i in r.indices step 2) { val x = proj.x(r[i]); val y = proj.y(r[i + 1]); if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y } }
            val bounds = Rect(minX.coerceAtLeast(0f), minY.coerceAtLeast(0f), maxX.coerceAtMost(size.width), maxY.coerceAtMost(size.height))
            val cx = bounds.center.x; val cy = bounds.center.y
            // Topographic look: the outline shrunk toward its center, clipped to the country.
            val contours = listOf(0.84f, 0.68f, 0.52f, 0.36f).map { outline(it, cx, cy) }
            val mesh = gridPath(size, 7.dp.toPx(), bounds)
            val fill = Brush.linearGradient(listOf(Tokens.violet.copy(alpha = 0.42f), Tokens.violet.copy(alpha = 0.22f), Tokens.cyan.copy(alpha = 0.30f)), bounds.topLeft, bounds.bottomRight)
            val edge = Brush.linearGradient(listOf(Palette.VioletLight, Tokens.cyanLight), bounds.topLeft, bounds.bottomRight)
            val depth = 2.dp.toPx()
            val glowWide = Stroke(7.dp.toPx(), join = StrokeJoin.Round)
            val glowMid = Stroke(3.dp.toPx(), join = StrokeJoin.Round)
            val line = Stroke(1.3.dp.toPx(), join = StrokeJoin.Round)
            val marker = if (latitude != null && longitude != null) Offset(proj.x(longitude.toFloat()), proj.y(latitude.toFloat()))
                .takeIf { it.x in 0f..size.width && it.y in 0f..size.height } else null
            val band = 34.dp.toPx()
            val rulers = rulerPath(size, 11.dp.toPx(), 4.dp.toPx(), 9.dp.toPx())
            val lock = bracketPath(bounds.inflate(6.dp.toPx()), 14.dp.toPx())
            val compassR = 15.dp.toPx()
            val compass = Offset(size.width - compassR - 10.dp.toPx(), size.height - compassR - 10.dp.toPx())
            val dash = PathEffect.dashPathEffect(floatArrayOf(3.dp.toPx(), 5.dp.toPx()))
            onDrawBehind {
                drawPath(grid, Tokens.cyan.copy(alpha = 0.06f), style = hair)
                // HUD furniture: rulers on two edges, target brackets around the country, a compass.
                drawPath(rulers, Tokens.cyan.copy(alpha = 0.35f), style = hair)
                drawPath(lock, Tokens.cyan.copy(alpha = 0.55f), style = Stroke(1.2.dp.toPx(), cap = StrokeCap.Round))
                drawCompass(compass, compassR)
                marker?.let {
                    // Faint dashed crosshair through the position, from edge to edge.
                    drawLine(Tokens.cyan.copy(alpha = 0.22f), Offset(0f, it.y), Offset(size.width, it.y), 1f, pathEffect = dash)
                    drawLine(Tokens.cyan.copy(alpha = 0.22f), Offset(it.x, 0f), Offset(it.x, size.height), 1f, pathEffect = dash)
                }
                // Depth: the outline repeated below itself, fading.
                for (k in 3 downTo 1) translate(0f, depth * k) { drawPath(path, Tokens.violet.copy(alpha = 0.10f)) }
                drawPath(path, fill)
                val t = clock.value
                clipPath(path) {
                    drawPath(mesh, Tokens.cyan.copy(alpha = 0.10f), style = hair)
                    contours.forEachIndexed { i, c -> drawPath(c, Tokens.cyanLight.copy(alpha = 0.30f - i * 0.05f), style = hair) }
                    if (t > 0) {
                        val y = bounds.top + ((t % 7000) / 7000f) * (bounds.height + band)
                        drawRect(Brush.verticalGradient(listOf(Color.Transparent, Tokens.cyan.copy(alpha = 0.32f)), y - band, y), Offset(0f, y - band), Size(size.width, band))
                        drawLine(Tokens.cyanLight.copy(alpha = 0.9f), Offset(0f, y), Offset(size.width, y), 1.dp.toPx())
                    }
                }
                drawPath(path, Tokens.violet.copy(alpha = 0.22f), style = glowWide)
                drawPath(path, Palette.VioletLight.copy(alpha = 0.40f), style = glowMid)
                drawPath(path, edge, style = line)
                marker?.let { drawMarker(it, t) }
            }
        })
}

private fun DrawScope.drawMarker(p: Offset, t: Long) {
    val ring = 9.dp.toPx()
    if (t > 0) {
        val phase = (t % 2400) / 2400f
        drawCircle(Tokens.cyan.copy(alpha = (1f - phase) * 0.8f), ring * 0.6f + 20.dp.toPx() * phase, p, style = Stroke(1.5.dp.toPx()))
    }
    // Slow orbit: two arcs turning around the position.
    val orbit = 17.dp.toPx()
    val turn = if (t > 0) (t % 12000) / 12000f * 360f else 0f
    rotate(turn, p) {
        for (start in listOf(20f, 200f)) drawArc(Palette.VioletLight.copy(alpha = 0.7f), start, 70f, false, p - Offset(orbit, orbit), Size(orbit * 2, orbit * 2), style = Stroke(1.2.dp.toPx(), cap = StrokeCap.Round))
    }
    drawCircle(Tokens.cyan.copy(alpha = 0.18f), ring, p)
    drawCircle(Tokens.cyan, ring, p, style = Stroke(1.5.dp.toPx()))
    drawCircle(Color.White, 3.dp.toPx(), p)
    val gap = ring + 3.dp.toPx(); val len = 8.dp.toPx(); val w = 1.dp.toPx()
    drawLine(Tokens.cyan, p - Offset(gap + len, 0f), p - Offset(gap, 0f), w, StrokeCap.Round)
    drawLine(Tokens.cyan, p + Offset(gap, 0f), p + Offset(gap + len, 0f), w, StrokeCap.Round)
    drawLine(Tokens.cyan, p - Offset(0f, gap + len), p - Offset(0f, gap), w, StrokeCap.Round)
    drawLine(Tokens.cyan, p + Offset(0f, gap), p + Offset(0f, gap + len), w, StrokeCap.Round)
}

/** Small compass: ring, cardinal ticks and a needle pointing north (north is up on this projection). */
private fun DrawScope.drawCompass(c: Offset, r: Float) {
    val color = Tokens.cyan
    drawCircle(Palette.Background.copy(alpha = 0.55f), r, c)
    drawCircle(color.copy(alpha = 0.45f), r, c, style = Stroke(1f))
    drawCircle(color.copy(alpha = 0.25f), r * 0.62f, c, style = Stroke(1f))
    for (k in 0 until 8) {
        val a = Math.toRadians(k * 45.0)
        val inner = if (k % 2 == 0) r * 0.72f else r * 0.84f
        val d = Offset(kotlin.math.sin(a).toFloat(), -kotlin.math.cos(a).toFloat())
        drawLine(color.copy(alpha = 0.6f), c + d * inner, c + d * r, 1f)
    }
    val needle = Path().apply { moveTo(c.x, c.y - r * 0.78f); lineTo(c.x + r * 0.2f, c.y); lineTo(c.x, c.y + r * 0.5f); lineTo(c.x - r * 0.2f, c.y); close() }
    drawPath(needle, Palette.VioletLight.copy(alpha = 0.35f))
    val north = Path().apply { moveTo(c.x, c.y - r * 0.78f); lineTo(c.x + r * 0.2f, c.y); lineTo(c.x - r * 0.2f, c.y); close() }
    drawPath(north, Tokens.cyanLight)
}

/** Tick marks along the top and left edges, a longer one every fifth, like a plotting table. */
private fun rulerPath(size: Size, step: Float, short: Float, long: Float) = Path().apply {
    var i = 0; var x = step
    while (x < size.width) { moveTo(x, 0f); lineTo(x, if (i % 5 == 4) long else short); x += step; i++ }
    i = 0; var y = step
    while (y < size.height) { moveTo(0f, y); lineTo(if (i % 5 == 4) long else short, y); y += step; i++ }
}

/** Four L-shaped corner brackets around [r], each arm [arm] long. */
private fun bracketPath(r: Rect, arm: Float) = Path().apply {
    val a = minOf(arm, r.width / 3, r.height / 3)
    moveTo(r.left, r.top + a); lineTo(r.left, r.top); lineTo(r.left + a, r.top)
    moveTo(r.right - a, r.top); lineTo(r.right, r.top); lineTo(r.right, r.top + a)
    moveTo(r.right, r.bottom - a); lineTo(r.right, r.bottom); lineTo(r.right - a, r.bottom)
    moveTo(r.left + a, r.bottom); lineTo(r.left, r.bottom); lineTo(r.left, r.bottom - a)
}

/** Thin HUD divider: a fading line with a diamond and a few ticks. */
@Composable
private fun HudDivider() {
    Canvas(Modifier.fillMaxWidth().height(8.dp)) {
        val y = size.height / 2
        drawLine(Brush.horizontalGradient(listOf(Tokens.cyan.copy(alpha = 0.6f), Tokens.violet.copy(alpha = 0.35f), Color.Transparent)), Offset(0f, y), Offset(size.width, y), 1f)
        val d = 3.dp.toPx()
        drawPath(Path().apply { moveTo(0f, y); lineTo(d, y - d); lineTo(2 * d, y); lineTo(d, y + d); close() }, Tokens.cyanLight)
        for (k in 1..3) { val x = size.width * (0.18f + k * 0.06f); drawLine(Tokens.cyan.copy(alpha = 0.45f), Offset(x, y - d), Offset(x, y + d), 1f) }
    }
}

/** Square grid of lines [step] apart over [area] (the whole [size] by default). */
private fun gridPath(size: Size, step: Float, area: Rect = Rect(Offset.Zero, size)) = Path().apply {
    var x = area.left; while (x <= area.right) { moveTo(x, area.top); lineTo(x, area.bottom); x += step }
    var y = area.top; while (y <= area.bottom) { moveTo(area.left, y); lineTo(area.right, y); y += step }
}

/** Manual choice of the country: a searchable list with names in Italian. [countries] null while loading. */
@Composable
fun CountryPickerDialog(countries: List<Pair<String, String>>?, current: String?, onPick: (String) -> Unit, onDismiss: () -> Unit) {
    var query by remember { mutableStateOf("") }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Scegli il paese") },
        text = {
            Column {
                Text("La mappa mostrerà questo paese finché non torni alla posizione automatica.", style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant)
                Spacer(Modifier.height(8.dp))
                OutlinedTextField(query, { query = it }, singleLine = true, leadingIcon = { Icon(Icons.Rounded.Search, null) },
                    placeholder = { Text("Cerca") }, modifier = Modifier.fillMaxWidth())
                Spacer(Modifier.height(8.dp))
                if (countries == null) CircularProgressIndicator(Modifier.padding(16.dp))
                else {
                    val q = query.trim()
                    val shown = if (q.isEmpty()) countries else countries.filter { (code, name) -> name.contains(q, true) || code.equals(q, true) }
                    LazyColumn(Modifier.heightIn(max = 360.dp)) {
                        items(shown, key = { it.first }) { (code, name) ->
                            Row(Modifier.fillMaxWidth().clip(RoundedCornerShape(8.dp)).clickable { onPick(code) }.padding(horizontal = 8.dp, vertical = 10.dp),
                                verticalAlignment = Alignment.CenterVertically) {
                                Text(name, style = MaterialTheme.typography.bodyLarge, modifier = Modifier.weight(1f),
                                    color = if (code == current) Tokens.cyan else MaterialTheme.colorScheme.onSurface)
                                Text(code, style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Chiudi") } },
    )
}
