package com.pcc.app.ui.components

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculateCentroid
import androidx.compose.foundation.gestures.calculatePan
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.core.home.GraphPoint
import com.pcc.core.home.GraphSim
import com.pcc.core.home.NoteGraph

/** One colour per memory area, the same as in Obsidian (ObsidianStyle.cs). */
fun areaColor(area: String): Color = when (area) {
    "profilo" -> Color(0xFFF8FAFC)
    "universita" -> Color(0xFF22D3EE)
    "progetti" -> Color(0xFF4ADE80)
    "personale" -> Color(0xFFF472B6)
    "preferenze" -> Color(0xFFFBBF24)
    "routine" -> Color(0xFF60A5FA)
    "conversazioni" -> Color(0xFF788196)
    else -> Color(0xFFA78BFA)
}

private val Sky = Color(0xFF04050A)
private val Line = Color(0xFF4A5390)
private val Highlight = Color(0xFF22D3EE)
private val Focused = Color(0xFF67E8F9)
private val GlowViolet = Color(0xFFA78BFA)

/** A soft round light of radius 1 around the origin: moved and scaled where it is needed, so one brush serves all. */
private fun light(color: Color, alpha: Float) =
    Brush.radialGradient(0f to color.copy(alpha = alpha), 0.45f to color.copy(alpha = alpha * 0.55f), 1f to Color.Transparent, center = Offset.Zero, radius = 1f)

private fun DrawScope.glow(brush: Brush, at: Offset, rx: Float, ry: Float = rx, alpha: Float = 1f) =
    withTransform({ translate(at.x, at.y); scale(rx, ry, Offset.Zero) }) { drawCircle(brush, 1f, Offset.Zero, alpha) }

/** The dark sky of the graph, with Aurora's three veils of light (the CSS written for Obsidian). */
fun Modifier.auroraSky(): Modifier {
    val violet = light(Color(0xFF8555F2), 0.24f)
    val cyan = light(Color(0xFF22D3EE), 0.17f)
    val pink = light(Color(0xFFF472B6), 0.11f)
    return clipToBounds().drawBehind {
        drawRect(Sky)
        glow(violet, Offset(size.width * 0.22f, size.height * 0.18f), size.width * 0.55f, size.height * 0.55f)
        glow(cyan, Offset(size.width * 0.82f, size.height * 0.80f), size.width * 0.52f, size.height * 0.55f)
        glow(pink, Offset(size.width * 0.78f, size.height * 0.14f), size.width * 0.42f, size.height * 0.45f)
    }
}

/**
 * The graph of Aurora's notes as Obsidian shows it with Aurora's style: glowing nodes and links, names under the nodes
 * (as many as fit without covering each other). With [onSelect] it moves and zooms with the fingers, a note can be
 * dragged and a tap picks it (its links light up, the rest fades). With [onOpen] it is the Home widget: a tap on a note
 * opens it, any other touch is left to the card (scrolling included).
 */
@Composable
fun NoteGraphView(
    graph: NoteGraph, modifier: Modifier = Modifier, selected: String? = null,
    onSelect: ((String?) -> Unit)? = null, onOpen: ((String) -> Unit)? = null,
) {
    val sim = remember(graph) { GraphSim(graph) }
    val links = remember(graph) { graph.links() }
    val degree = remember(graph) { IntArray(graph.nodes.size).also { d -> links.forEach { (a, b) -> d[a]++; d[b]++ } } }
    val order = remember(graph) { graph.nodes.indices.sortedByDescending { degree[it] + if (graph.nodes[it].profile) 1000 else 0 } }
    val near = remember(graph, selected) { selected?.let { graph.neighbours(it) + it } }
    var zoom by remember(graph) { mutableFloatStateOf(1f) }
    var pan by remember(graph) { mutableStateOf(Offset.Zero) }
    // Counts the frames of movement: reading it redraws the graph.
    var frame by remember(graph) { mutableIntStateOf(0) }
    var drags by remember(graph) { mutableIntStateOf(0) }
    val born = remember(graph) { Animatable(0f) }
    LaunchedEffect(graph) { born.animateTo(1f, tween(1100, easing = FastOutSlowInEasing)) }
    LaunchedEffect(sim, drags) {
        while (drags > 0 && sim.step()) {
            frame++
            withFrameNanos { }
        }
    }
    val measurer = rememberTextMeasurer()
    val interactive = onSelect != null
    val small = !interactive
    // Measured once, not at every frame of the animation.
    val density = LocalDensity.current
    val names = remember(graph, small, measurer, density) {
        val style = TextStyle(color = Color(0xFFE6E9F5), fontSize = if (small) 9.sp else 11.sp, shadow = Shadow(GlowViolet, blurRadius = 8f))
        val width = with(density) { (if (small) 90.dp else 150.dp).roundToPx() }
        graph.nodes.map { measurer.measure(it.title, style, overflow = TextOverflow.Ellipsis, maxLines = 1, constraints = Constraints(maxWidth = width)) }
    }
    val select by rememberUpdatedState(onSelect)
    val open by rememberUpdatedState(onOpen)
    val current by rememberUpdatedState(selected)

    // Room around the nodes for their lights and names.
    val side = if (small) 20.dp else 36.dp
    val top = if (small) 10.dp else 28.dp
    val bottom = if (small) 22.dp else 40.dp

    class Frame(val halfW: Float, val halfH: Float, val middle: Offset) {
        fun place(p: GraphPoint) = Offset(middle.x + p.x * halfW * zoom + pan.x, middle.y + p.y * halfH * zoom + pan.y)
        fun back(at: Offset) = GraphPoint((at.x - middle.x - pan.x) / (halfW * zoom), (at.y - middle.y - pan.y) / (halfH * zoom))
    }
    fun Density.frameOf(width: Float, height: Float): Frame {
        val halfH = ((height - top.toPx() - bottom.toPx()) / 2).coerceAtLeast(1f)
        return Frame((width / 2 - side.toPx()).coerceAtLeast(1f), halfH, Offset(width / 2, top.toPx() + halfH))
    }
    fun Density.hit(f: Frame, at: Offset): Int? {
        val points = sim.points().map(f::place)
        return points.indices.minByOrNull { (points[it] - at).getDistanceSquared() }?.takeIf { (points[it] - at).getDistance() <= 24.dp.toPx() }
    }

    val gestures = when {
        interactive -> Modifier.pointerInput(graph) {
            awaitEachGesture {
                val down = awaitFirstDown()
                val f = frameOf(size.width.toFloat(), size.height.toFloat())
                val node = hit(f, down.position)
                var moved = false
                var several = false
                var travel = Offset.Zero
                do {
                    val event = awaitPointerEvent()
                    if (event.changes.count { it.pressed } > 1) several = true
                    travel += event.calculatePan()
                    if (several || travel.getDistance() > viewConfiguration.touchSlop) moved = true
                    if (moved) {
                        if (node != null && !several) {
                            event.changes.firstOrNull { it.id == down.id && it.pressed }?.let {
                                val still = !sim.moving
                                sim.drag(node, f.back(it.position))
                                frame++
                                if (still) drags++
                            }
                        } else {
                            val next = (zoom * event.calculateZoom()).coerceIn(0.6f, 6f)
                            val centroid = event.calculateCentroid(useCurrent = false)
                            if (centroid != Offset.Unspecified) {
                                // Zoom around the fingers.
                                val around = centroid - f.middle
                                pan = (pan - around) * (next / zoom) + around + event.calculatePan()
                                zoom = next
                            }
                        }
                        event.changes.forEach { if (it.positionChanged()) it.consume() }
                    }
                } while (event.changes.any { it.pressed })
                sim.release()
                if (!moved) {
                    val id = node?.let { graph.nodes[it].id }
                    select?.invoke(if (id == current) null else id)
                }
            }
        }
        onOpen != null -> Modifier.pointerInput(graph) {
            awaitEachGesture {
                val down = awaitFirstDown()
                val node = hit(frameOf(size.width.toFloat(), size.height.toFloat()), down.position) ?: return@awaitEachGesture
                down.consume()
                waitForUpOrCancellation()?.let {
                    it.consume()
                    open?.invoke(graph.nodes[node].id)
                }
            }
        }
        else -> Modifier
    }

    val violet = remember { light(GlowViolet, 0.75f) }
    val halos = remember(graph) { graph.nodes.map { light(areaColor(if (it.profile) "profilo" else it.area), 0.55f) } }

    Canvas(modifier.clipToBounds().then(gestures).semantics { contentDescription = "Grafo delle note: ${graph.nodes.size} note" }) {
        frame // redraw while the notes move
        val f = frameOf(size.width, size.height)
        // The notes open out from the middle when the graph appears.
        val t = born.value
        val points = sim.points().map { f.place(GraphPoint(it.x * (0.35f + 0.65f * t), it.y * (0.35f + 0.65f * t))) }
        links.forEach { (a, b) ->
            val touched = near != null && (graph.nodes[a].id == selected || graph.nodes[b].id == selected)
            val alpha = t * if (near == null || touched) 1f else 0.18f
            val color = if (touched) Highlight else Line
            drawLine(color.copy(alpha = 0.16f * alpha), points[a], points[b], strokeWidth = 5.dp.toPx(), cap = StrokeCap.Round)
            drawLine(color.copy(alpha = 0.80f * alpha), points[a], points[b], strokeWidth = (if (touched) 1.6.dp else 0.9.dp).toPx())
        }
        val radii = FloatArray(graph.nodes.size) { i ->
            ((if (small) 2.8f else 5f) + minOf(degree[i], 8) * (if (small) 0.35f else 0.6f) + if (graph.nodes[i].profile) (if (small) 1.5f else 3f) else 0f).dp.toPx()
        }
        graph.nodes.forEachIndexed { i, node ->
            val lit = near == null || node.id in near
            val alpha = t * if (lit) 1f else 0.18f
            val color = if (node.id == selected) Focused else areaColor(if (node.profile) "profilo" else node.area)
            if (lit) {
                glow(halos[i], points[i], radii[i] * 4f, alpha = t * 0.7f)
                glow(violet, points[i], radii[i] * 2f, alpha = t * 0.7f)
            }
            drawCircle(color.copy(alpha = alpha), radii[i], points[i])
            if (node.id == selected) drawCircle(Color.White, radii[i] + 3.dp.toPx(), points[i], style = Stroke(1.5.dp.toPx()))
        }
        // Names under the nodes: the picked note and its links, otherwise all of them, the most linked first.
        // None covers another name or a node, so zooming in shows more.
        val used = MutableList(points.size) { Rect(points[it], radii[it]) }
        val named = if (near == null) order else order.filter { graph.nodes[it].id in near }.sortedBy { if (graph.nodes[it].id == selected) 0 else 1 }
        for (i in named) {
            val p = points[i]
            if (p.x < 0 || p.y < 0 || p.x > size.width || p.y > size.height) continue
            val text = names[i]
            val at = Offset((p.x - text.size.width / 2f).coerceIn(0f, (size.width - text.size.width).coerceAtLeast(0f)), p.y + radii[i] + 3.dp.toPx())
            val box = Rect(at, Size(text.size.width.toFloat(), text.size.height.toFloat()))
            if (box.bottom > size.height || used.any { it.overlaps(box) }) continue
            used += box
            drawText(text, topLeft = at, alpha = 0.78f * t)
        }
    }
}
