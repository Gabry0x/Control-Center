package com.pcc.core.dashboard

import kotlinx.serialization.Serializable

/** A widget placed on the dashboard grid: top-left cell ([x], [y]) and span ([w] columns × [h] rows). */
@Serializable
data class GridItem(val id: String, val x: Int, val y: Int, val w: Int, val h: Int) {
    val right get() = x + w
    val bottom get() = y + h
    fun overlaps(o: GridItem) = x < o.right && o.x < right && y < o.bottom && o.y < bottom
}

/** A widget size in grid cells. */
@Serializable
data class Span(val w: Int, val h: Int) {
    override fun toString() = "$w×$h"
}

/**
 * Size limits of a widget, in cells. Cells keep about the same physical size on every screen
 * (see [DashboardGrid.columnsFor]), so the limits mean the same thing on a phone and on a tablet.
 */
data class SizeRules(val min: Span, val default: Span, val max: Span, val presets: List<Span> = listOf(min, default, max).distinct()) {
    init {
        require(min.w in 1..max.w && min.h in 1..max.h) { "min must be within max" }
        require(default.w in min.w..max.w && default.h in min.h..max.h) { "default must be within min..max" }
    }

    /** [w]×[h] limited to these rules and to a grid of [columns]. */
    fun clamp(w: Int, h: Int, columns: Int): Span {
        val maxW = max.w.coerceAtMost(columns)
        val minW = min.w.coerceAtMost(maxW)
        return Span(w.coerceIn(minW, maxW), h.coerceIn(min.h, max.h))
    }
}

/**
 * Launcher-style grid engine for the dashboard. Pure functions over immutable lists, so the UI can compute a
 * preview while a widget is dragged and commit it only on drop.
 *
 * Invariants of every layout it returns: no two items overlap, every item lies within the columns, sizes
 * respect each widget's [SizeRules], and the layout is compacted upwards (no empty row above an item that could
 * move up), which is what fills free space automatically.
 */
object DashboardGrid {
    /** Allowed column counts, from a phone in portrait to a large window. */
    val COLUMN_STEPS = listOf(4, 6, 8, 12)

    /** Columns for an available width (in dp): cells stay about 80–120 dp wide, like launcher cells. */
    fun columnsFor(widthDp: Float): Int = when {
        widthDp >= 1200f -> 12
        widthDp >= 840f -> 8
        widthDp >= 600f -> 6
        else -> 4
    }

    /** Index of the first free row below every item. */
    fun bottom(items: List<GridItem>): Int = items.maxOfOrNull { it.bottom } ?: 0

    /** True when no two items overlap and all are inside [columns]. */
    fun isValid(items: List<GridItem>, columns: Int): Boolean {
        if (items.any { it.x < 0 || it.y < 0 || it.w < 1 || it.h < 1 || it.right > columns }) return false
        if (items.map { it.id }.toSet().size != items.size) return false
        val grid = Occupancy(columns)
        return items.all { if (grid.fits(it.x, it.y, it.w, it.h)) { grid.mark(it); true } else false }
    }

    /** Reading order (top to bottom, then left to right). */
    fun readingOrder(items: List<GridItem>): List<GridItem> = items.sortedWith(compareBy({ it.y }, { it.x }))

    /** Moves every item as far up as it can go without overlapping, keeping its column. */
    fun compact(items: List<GridItem>, columns: Int): List<GridItem> {
        val grid = Occupancy(columns)
        val placed = readingOrder(items).map { item ->
            var y = 0
            while (!grid.fits(item.x, y, item.w, item.h)) y++
            item.copy(y = y).also(grid::mark)
        }
        return restoreOrder(items, placed)
    }

    /**
     * Moves [id] to cell ([x], [y]). The moved widget keeps the target cell; widgets it lands on make room:
     * one that fits into the cell the moved widget left takes it (a swap), the others slide down. Then the layout
     * is compacted.
     */
    fun move(items: List<GridItem>, id: String, x: Int, y: Int, columns: Int): List<GridItem> {
        val item = items.firstOrNull { it.id == id } ?: return items
        val target = item.copy(x = x.coerceIn(0, (columns - item.w).coerceAtLeast(0)), y = y.coerceAtLeast(0))
        if (target == item) return items
        return resolve(items, target, swapSlot = item, columns = columns)
    }

    /** Resizes [id] to [w]×[h] (clamped to [rules] and to the columns); neighbours slide to make room. */
    fun resize(items: List<GridItem>, id: String, w: Int, h: Int, rules: SizeRules, columns: Int): List<GridItem> {
        val item = items.firstOrNull { it.id == id } ?: return items
        val span = rules.clamp(w, h, columns)
        val target = item.copy(w = span.w, h = span.h, x = item.x.coerceAtMost(columns - span.w))
        if (target == item) return items
        return resolve(items, target, swapSlot = null, columns = columns)
    }

    /** Adds [id] with [span] at the first free place in reading order (holes first, then below everything). */
    fun add(items: List<GridItem>, id: String, span: Span, columns: Int): List<GridItem> {
        if (items.any { it.id == id }) return items
        val w = span.w.coerceIn(1, columns)
        val grid = Occupancy(columns).apply { items.forEach(::mark) }
        val (x, y) = grid.firstFree(w, span.h)
        return items + GridItem(id, x, y, w, span.h)
    }

    /** Removes [id] and lets the widgets below move up. */
    fun remove(items: List<GridItem>, id: String, columns: Int): List<GridItem> =
        if (items.none { it.id == id }) items else compact(items.filterNot { it.id == id }, columns)

    /**
     * Builds the layout for a grid of [columns] from one made for another column count: widgets keep their size
     * (cells have about the same physical size) and their reading order, and fill the new width from the top.
     */
    fun reflow(items: List<GridItem>, columns: Int, rulesOf: (String) -> SizeRules): List<GridItem> {
        var out = emptyList<GridItem>()
        readingOrder(items).forEach { item ->
            out = add(out, item.id, rulesOf(item.id).clamp(item.w, item.h, columns), columns)
        }
        return compact(out, columns)
    }

    /**
     * Repairs a layout read from disk or produced by an older version: unknown ids and duplicates are dropped,
     * sizes are clamped, items outside the grid or overlapping are placed again in a free spot, and the result is
     * compacted.
     */
    fun normalize(items: List<GridItem>, columns: Int, rulesOf: (String) -> SizeRules?): List<GridItem> {
        val grid = Occupancy(columns)
        val seen = HashSet<String>()
        val kept = mutableListOf<GridItem>()
        val misplaced = mutableListOf<GridItem>()
        readingOrder(items).forEach { raw ->
            val rules = rulesOf(raw.id) ?: return@forEach
            if (!seen.add(raw.id)) return@forEach
            val span = rules.clamp(raw.w, raw.h, columns)
            val item = raw.copy(w = span.w, h = span.h, x = raw.x.coerceIn(0, columns - span.w), y = raw.y.coerceAtLeast(0))
            if (grid.fits(item.x, item.y, item.w, item.h)) { grid.mark(item); kept += item } else misplaced += item
        }
        misplaced.forEach { item ->
            val (x, y) = grid.firstFree(item.w, item.h)
            kept += item.copy(x = x, y = y).also(grid::mark)
        }
        return restoreOrder(items, compact(kept, columns))
    }

    /** [fixed] keeps its cell; the others are placed again in reading order, as high as they fit. */
    private fun resolve(items: List<GridItem>, fixed: GridItem, swapSlot: GridItem?, columns: Int): List<GridItem> {
        val grid = Occupancy(columns).apply { mark(fixed) }
        val placed = ArrayList<GridItem>(items.size)
        placed += fixed
        var swapUsed = false
        readingOrder(items).forEach { o ->
            if (o.id == fixed.id) return@forEach
            val x = o.x.coerceIn(0, (columns - o.w).coerceAtLeast(0))
            val next = when {
                !o.copy(x = x).overlaps(fixed) && grid.fits(x, o.y, o.w, o.h) -> o.copy(x = x)
                // Swap: the widget under the dropped one moves into the cell the dropped one came from.
                swapSlot != null && !swapUsed && o.overlaps(fixed) && o.w <= swapSlot.w && o.h <= swapSlot.h &&
                    swapSlot.x + o.w <= columns && grid.fits(swapSlot.x, swapSlot.y, o.w, o.h) -> {
                    swapUsed = true
                    o.copy(x = swapSlot.x, y = swapSlot.y)
                }
                else -> { var y = o.y; while (!grid.fits(x, y, o.w, o.h)) y++; o.copy(x = x, y = y) }
            }
            grid.mark(next)
            placed += next
        }
        return restoreOrder(items, compact(placed, columns))
    }

    /** Keeps the caller's list order (stable keys in the UI) with the new positions. */
    private fun restoreOrder(original: List<GridItem>, updated: List<GridItem>): List<GridItem> {
        val byId = updated.associateBy { it.id }
        val ids = original.mapTo(LinkedHashSet()) { it.id }
        return ids.mapNotNull { byId[it] } + updated.filter { it.id !in ids }
    }
}

/** Bitmap of taken cells, grown on demand. Makes placement O(cells of the item) instead of O(items). */
internal class Occupancy(private val columns: Int) {
    private val rows = ArrayList<BooleanArray>()

    private fun row(y: Int): BooleanArray {
        while (rows.size <= y) rows += BooleanArray(columns)
        return rows[y]
    }

    fun fits(x: Int, y: Int, w: Int, h: Int): Boolean {
        if (x < 0 || y < 0 || x + w > columns) return false
        for (r in y until y + h) {
            if (r >= rows.size) return true
            val cells = rows[r]
            for (c in x until x + w) if (cells[c]) return false
        }
        return true
    }

    fun mark(item: GridItem) {
        for (r in item.y until item.bottom) { val cells = row(r); for (c in item.x until minOf(item.right, columns)) cells[c] = true }
    }

    /** First cell, in reading order, where a [w]×[h] item fits. */
    fun firstFree(w: Int, h: Int): Pair<Int, Int> {
        var y = 0
        while (true) {
            for (x in 0..(columns - w)) if (fits(x, y, w, h)) return x to y
            y++
        }
    }
}
