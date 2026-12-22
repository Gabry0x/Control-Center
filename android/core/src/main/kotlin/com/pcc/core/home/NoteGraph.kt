package com.pcc.core.home

import kotlinx.serialization.Serializable
import kotlin.math.cos
import kotlin.math.sin
import kotlin.math.sqrt

@Serializable
data class GraphNode(val id: String, val title: String, val area: String = "generale", val profile: Boolean = false)

/** Aurora's notes and the links between them (GET /memory/graph): no note text. */
@Serializable
data class NoteGraph(val nodes: List<GraphNode> = emptyList(), val edges: List<List<String>> = emptyList()) {
    /** Edges as pairs of node positions, without the ones pointing nowhere. */
    fun links(): List<Pair<Int, Int>> {
        val at = nodes.withIndex().associate { it.value.id to it.index }
        return edges.mapNotNull { e ->
            val a = e.getOrNull(0)?.let(at::get)
            val b = e.getOrNull(1)?.let(at::get)
            if (a == null || b == null || a == b) null else a to b
        }
    }

    fun neighbours(id: String): Set<String> =
        edges.mapNotNull { e -> if (e.size < 2) null else if (e[0] == id) e[1] else if (e[1] == id) e[0] else null }.toSet()

    /** Only the notes of [area] and the links among them. */
    fun only(area: String?): NoteGraph {
        if (area == null) return this
        val kept = nodes.filter { it.area == area }
        val ids = kept.map { it.id }.toSet()
        return NoteGraph(kept, edges.filter { it.size >= 2 && it[0] in ids && it[1] in ids })
    }
}

data class GraphPoint(val x: Float, val y: Float)

/**
 * A still force layout, as in Obsidian: linked notes pull together, all notes push apart, a light pull keeps them around
 * the middle. Always the same picture for the same notes (no random start). Coordinates are in -1..1.
 */
object GraphLayout {
    fun of(graph: NoteGraph, steps: Int = 300): List<GraphPoint> = GraphSim(graph, steps).points()
}

/**
 * The same forces kept alive: settled when created, then a note can be dragged and the linked ones follow it, as in
 * Obsidian. [step] moves one frame and says when everything is still again, so nothing runs while nobody touches it.
 */
class GraphSim(graph: NoteGraph, steps: Int = 300) {
    private val n = graph.nodes.size
    private val links = graph.links()
    private val ideal = sqrt(3.0 / maxOf(n, 1))
    // Start on a spiral (golden angle): no two notes in the same place.
    private val x = DoubleArray(n) { sqrt((it + 0.5) / n) * cos(it * 2.399963) }
    private val y = DoubleArray(n) { sqrt((it + 0.5) / n) * sin(it * 2.399963) }
    private var held = -1
    private var heat = 0.0
    // The frame of the settled picture: it does not move while a note is dragged.
    private val cx: Double
    private val cy: Double
    private val half: Double

    init {
        val rounds = if (n > 250) steps / 3 else steps
        if (n > 1) for (step in 0 until rounds) move(0.1 * (1.0 - step.toDouble() / rounds) + 0.002)
        // Centred and scaled to fill -1..1.
        cx = if (n > 1) (x.max() + x.min()) / 2 else x.firstOrNull() ?: 0.0
        cy = if (n > 1) (y.max() + y.min()) / 2 else y.firstOrNull() ?: 0.0
        half = if (n > 1) maxOf(x.max() - x.min(), y.max() - y.min(), 1e-6) / 2 else 1.0
    }

    fun points(): List<GraphPoint> = List(n) { GraphPoint(((x[it] - cx) / half).toFloat(), ((y[it] - cy) / half).toFloat()) }

    /** Keeps note [index] under the finger, at [to]. */
    fun drag(index: Int, to: GraphPoint) {
        if (index !in 0 until n) return
        held = index
        x[index] = cx + to.x * half
        y[index] = cy + to.y * half
        heat = DRAG_HEAT
    }

    val moving: Boolean get() = heat >= STILL

    fun release() {
        held = -1
    }

    /** One frame of movement; false when the notes are still. */
    fun step(): Boolean {
        if (heat < STILL) return false
        move(heat, live = true)
        if (held < 0) heat *= 0.95
        return true
    }

    private fun move(most: Double, live: Boolean = false) {
        val dx = DoubleArray(n)
        val dy = DoubleArray(n)
        for (i in 0 until n) for (j in i + 1 until n) {
            val ex = x[i] - x[j]
            val ey = y[i] - y[j]
            val d2 = (ex * ex + ey * ey).coerceAtLeast(1e-6)
            val push = ideal * ideal / d2
            dx[i] += ex * push; dy[i] += ey * push
            dx[j] -= ex * push; dy[j] -= ey * push
        }
        for ((a, b) in links) {
            val ex = x[a] - x[b]
            val ey = y[a] - y[b]
            val pull = sqrt(ex * ex + ey * ey) / ideal * 0.6
            dx[a] -= ex * pull; dy[a] -= ey * pull
            dx[b] += ex * pull; dy[b] += ey * pull
        }
        for (i in 0 until n) {
            if (i == held) continue
            dx[i] -= x[i] * 0.35; dy[i] -= y[i] * 0.35
            val len = sqrt(dx[i] * dx[i] + dy[i] * dy[i])
            if (len > 0) {
                // Alive, the step shrinks with the force near the rest point, so notes do not tremble.
                val by = minOf(if (live) len * 0.05 else len, most)
                x[i] += dx[i] / len * by
                y[i] += dy[i] / len * by
            }
        }
    }

    private companion object {
        const val DRAG_HEAT = 0.03
        const val STILL = 0.0008
    }
}
