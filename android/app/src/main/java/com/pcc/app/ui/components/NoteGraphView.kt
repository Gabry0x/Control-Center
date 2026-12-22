package com.pcc.app.ui.components

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.core.home.GraphLayout
import com.pcc.core.home.GraphPoint
import com.pcc.core.home.NoteGraph

/** One colour per memory area, the same as in Obsidian. */
fun areaColor(area: String): Color = when (area) {
    "profilo" -> Color(0xFFEEF0FF)
    "universita" -> Color(0xFF22D3EE)
    "progetti" -> Color(0xFF4ADE80)
    "personale" -> Color(0xFFA78BFA)
    "preferenze" -> Color(0xFFFBBF24)
    "routine" -> Color(0xFF60A5FA)
    "conversazioni" -> Color(0xFF858DA2)
    else -> Color(0xFFF472B6)
}

/**
 * The graph of Aurora's notes. With [onSelect] it moves and zooms with the fingers and a tap picks a note (its links
 * light up, the rest fades); without it, it is a still picture (the Home widget).
 */
@Composable
fun NoteGraphView(graph: NoteGraph, modifier: Modifier = Modifier, selected: String? = null, onSelect: ((String?) -> Unit)? = null) {
    val layout = remember(graph) { GraphLayout.of(graph) }
    val links = remember(graph) { graph.links() }
    val degree = remember(graph) { IntArray(graph.nodes.size).also { d -> links.forEach { (a, b) -> d[a]++; d[b]++ } } }
    val near = remember(graph, selected) { selected?.let { graph.neighbours(it) + it } }
    var zoom by remember(graph) { mutableFloatStateOf(1f) }
    var pan by remember(graph) { mutableStateOf(Offset.Zero) }
    val measurer = rememberTextMeasurer()
    val interactive = onSelect != null
    val select by rememberUpdatedState(onSelect)
    val current by rememberUpdatedState(selected)

    fun place(p: GraphPoint, width: Float, height: Float, margin: Float): Offset {
        val halfW = (width / 2 - margin).coerceAtLeast(1f)
        val halfH = (height / 2 - margin).coerceAtLeast(1f)
        return Offset(width / 2 + p.x * halfW * zoom + pan.x, height / 2 + p.y * halfH * zoom + pan.y)
    }

    val gestures = if (!interactive) Modifier else Modifier
        .pointerInput(graph) {
            detectTransformGestures { centroid, move, factor, _ ->
                val next = (zoom * factor).coerceIn(0.6f, 6f)
                val middle = Offset(size.width / 2f, size.height / 2f)
                // Zoom around the fingers.
                pan = (pan - (centroid - middle)) * (next / zoom) + (centroid - middle) + move
                zoom = next
            }
        }
        .pointerInput(graph) {
            detectTapGestures { at ->
                val margin = 28.dp.toPx()
                val hit = layout.indices.minByOrNull { (place(layout[it], size.width.toFloat(), size.height.toFloat(), margin) - at).getDistanceSquared() }
                    ?.takeIf { (place(layout[it], size.width.toFloat(), size.height.toFloat(), margin) - at).getDistance() <= 28.dp.toPx() }
                val id = hit?.let { graph.nodes[it].id }
                select?.invoke(if (id == current) null else id)
            }
        }

    Canvas(modifier.clipToBounds().then(gestures).semantics { contentDescription = "Grafo delle note: ${graph.nodes.size} note" }) {
        val margin = (if (interactive) 28.dp else 8.dp).toPx()
        val points = layout.map { place(it, size.width, size.height, margin) }
        links.forEach { (a, b) ->
            val lit = near == null || (graph.nodes[a].id == selected || graph.nodes[b].id == selected)
            drawLine(if (near != null && lit) Color(0xFFA78BFA) else Color(0xFF8B93B8).copy(alpha = if (lit) 0.30f else 0.08f),
                points[a], points[b], strokeWidth = (if (near != null && lit) 1.8.dp else 1.dp).toPx())
        }
        val small = !interactive
        graph.nodes.forEachIndexed { i, node ->
            val lit = near == null || node.id in near
            val color = areaColor(if (node.profile) "profilo" else node.area)
            val radius = ((if (small) 2.5f else 4f) + minOf(degree[i], 8) * (if (small) 0.4f else 0.9f) + if (node.profile) 2f else 0f).dp.toPx()
            if (lit) drawCircle(color.copy(alpha = 0.18f), radius * 2.2f, points[i])
            drawCircle(color.copy(alpha = if (lit) 1f else 0.18f), radius, points[i])
            if (node.id == selected) drawCircle(Color.White, radius + 3.dp.toPx(), points[i], style = androidx.compose.ui.graphics.drawscope.Stroke(1.5.dp.toPx()))
        }
        if (!interactive) return@Canvas
        // Titles: of the picked note and its links; otherwise of the most linked ones, more of them when zoomed in.
        val named = if (near != null) graph.nodes.indices.filter { graph.nodes[it].id in near }
        else graph.nodes.indices.sortedByDescending { degree[it] + if (graph.nodes[it].profile) 100 else 0 }.take((8 * zoom * zoom).toInt())
        val style = TextStyle(color = Color(0xFFE6E9F5), fontSize = 11.sp)
        val used = mutableListOf<androidx.compose.ui.geometry.Rect>()
        named.forEach { i ->
            val p = points[i]
            if (p.x < 0 || p.y < 0 || p.x > size.width || p.y > size.height) return@forEach
            val text = measurer.measure(graph.nodes[i].title, style, overflow = TextOverflow.Ellipsis, maxLines = 1,
                constraints = Constraints(maxWidth = 150.dp.roundToPx()))
            val at = Offset((p.x - text.size.width / 2f).coerceIn(0f, (size.width - text.size.width).coerceAtLeast(0f)), p.y + 11.dp.toPx())
            val box = androidx.compose.ui.geometry.Rect(at, Size(text.size.width.toFloat(), text.size.height.toFloat()))
            // No title over another: the more linked one keeps the place.
            if (used.none { it.overlaps(box) } || graph.nodes[i].id == selected) { used += box; drawText(text, topLeft = at) }
        }
    }
}
