package com.pcc.core

import com.pcc.core.dashboard.DashboardGrid
import com.pcc.core.dashboard.DashboardState
import com.pcc.core.dashboard.GridItem
import com.pcc.core.dashboard.SizeRules
import com.pcc.core.dashboard.Span
import com.pcc.core.dashboard.WidgetCatalog
import com.pcc.core.dashboard.WidgetOptions
import com.pcc.core.model.ActionJson
import kotlin.random.Random
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class DashboardGridTest {
    private val any = SizeRules(Span(1, 1), Span(2, 2), Span(12, 12))
    private fun item(id: String, x: Int, y: Int, w: Int = 2, h: Int = 2) = GridItem(id, x, y, w, h)
    private fun List<GridItem>.at(id: String) = first { it.id == id }
    private fun assertValid(items: List<GridItem>, columns: Int) =
        assertTrue(DashboardGrid.isValid(items, columns), "invalid layout for $columns columns: $items")

    /** The phone's default: CPU RAM / GPU DISK in a 2×2 block of small cards, Spotify below at full width. */
    private val phone = listOf(item("cpu", 0, 0), item("ram", 2, 0), item("gpu", 0, 2), item("disk", 2, 2), item("spotify", 0, 4, 4, 4))

    // ------------------------------------------------------------------ columns / responsive

    @Test fun `columns grow with the window width`() {
        assertEquals(4, DashboardGrid.columnsFor(390f))   // phone, portrait
        assertEquals(6, DashboardGrid.columnsFor(700f))   // small tablet / narrow window
        assertEquals(8, DashboardGrid.columnsFor(900f))   // phone landscape, tablet
        assertEquals(12, DashboardGrid.columnsFor(1400f)) // large window
        DashboardGrid.COLUMN_STEPS.forEach { assertTrue(it in DashboardGrid.COLUMN_STEPS) }
    }

    @Test fun `reflow to a wider grid keeps sizes and reading order and puts the hardware cards on one row`() {
        val wide = DashboardGrid.reflow(phone, 8) { any }
        assertValid(wide, 8)
        assertEquals(listOf(0, 2, 4, 6), listOf("cpu", "ram", "gpu", "disk").map { wide.at(it).x })
        assertTrue(listOf("cpu", "ram", "gpu", "disk").all { wide.at(it).y == 0 })
        assertEquals(Span(4, 4), wide.at("spotify").let { Span(it.w, it.h) })
        assertEquals(DashboardGrid.readingOrder(phone).map { it.id }, DashboardGrid.readingOrder(wide).map { it.id })
    }

    @Test fun `reflow to a narrower grid never leaves the grid`() {
        val wide = listOf(item("a", 0, 0, 8, 2), item("b", 8, 0, 4, 3), item("c", 0, 2, 6, 2))
        val rules = SizeRules(Span(2, 2), Span(4, 2), Span(8, 4))
        DashboardGrid.COLUMN_STEPS.forEach { cols ->
            val out = DashboardGrid.reflow(wide, cols) { rules }
            assertValid(out, cols)
            assertEquals(3, out.size)
        }
    }

    // ------------------------------------------------------------------ move

    @Test fun `dropping a card on its neighbour swaps them`() {
        val out = DashboardGrid.move(phone, "cpu", 2, 0, 4)
        assertValid(out, 4)
        assertEquals(2 to 0, out.at("cpu").let { it.x to it.y })
        assertEquals(0 to 0, out.at("ram").let { it.x to it.y })
    }

    @Test fun `moving a card down makes the others move up`() {
        val out = DashboardGrid.move(phone, "cpu", 0, 4, 4)
        assertValid(out, 4)
        // GPU (same column, below) takes CPU's place; CPU sits where GPU was.
        assertEquals(0, out.at("gpu").y)
        assertEquals(2, out.at("cpu").y)
    }

    @Test fun `dropping a large card pushes the overlapped cards down`() {
        val out = DashboardGrid.move(phone, "spotify", 0, 0, 4)
        assertValid(out, 4)
        assertEquals(0, out.at("spotify").y)
        listOf("cpu", "ram", "gpu", "disk").forEach { assertTrue(out.at(it).y >= 4, "$it must be below Spotify: $out") }
        // Order among the pushed cards is kept.
        assertEquals(listOf("spotify", "cpu", "ram", "gpu", "disk"), DashboardGrid.readingOrder(out).map { it.id })
    }

    @Test fun `move is clamped inside the grid`() {
        val out = DashboardGrid.move(phone, "spotify", 3, -5, 4)
        assertValid(out, 4)
        assertEquals(0, out.at("spotify").x)
    }

    @Test fun `free space is filled automatically`() {
        val holes = listOf(item("a", 0, 6), item("b", 2, 3))
        val out = DashboardGrid.compact(holes, 4)
        assertEquals(0, out.at("a").y)
        assertEquals(0, out.at("b").y)
    }

    @Test fun `moving every widget to every cell always gives a valid layout`() {
        val state = DashboardState.fromWidgets(WidgetCatalog.all.map { it.id })
        DashboardGrid.COLUMN_STEPS.forEach { cols ->
            val layout = state.layoutFor(cols)
            val rows = DashboardGrid.bottom(layout) + 2
            layout.forEach { w ->
                for (x in 0 until cols) for (y in 0 until rows) {
                    val out = DashboardGrid.move(layout, w.id, x, y, cols)
                    assertValid(out, cols)
                    assertEquals(layout.map { it.id }.toSet(), out.map { it.id }.toSet())
                    assertEquals(layout.map { it.w to it.h }, out.map { it.w to it.h }, "move must not resize")
                }
            }
        }
    }

    // ------------------------------------------------------------------ resize

    @Test fun `widening a card moves its neighbour below`() {
        val out = DashboardGrid.resize(phone, "cpu", 4, 2, any, 4)
        assertValid(out, 4)
        assertEquals(4, out.at("cpu").w)
        assertTrue(out.at("ram").y >= 2)
    }

    @Test fun `growing taller and shrinking reorganize the column`() {
        val taller = DashboardGrid.resize(phone, "cpu", 2, 4, any, 4)
        assertValid(taller, 4)
        assertEquals(4, taller.at("gpu").y)
        val back = DashboardGrid.resize(taller, "cpu", 2, 2, any, 4)
        assertValid(back, 4)
        assertEquals(2, back.at("gpu").y)
    }

    @Test fun `resize respects the widget limits and the columns`() {
        val rules = SizeRules(Span(2, 2), Span(2, 2), Span(4, 3))
        val big = DashboardGrid.resize(phone, "cpu", 10, 10, rules, 4)
        assertEquals(Span(4, 3), big.at("cpu").let { Span(it.w, it.h) })
        val small = DashboardGrid.resize(phone, "cpu", 1, 1, rules, 4)
        assertEquals(Span(2, 2), small.at("cpu").let { Span(it.w, it.h) })
        val atEdge = DashboardGrid.resize(phone, "ram", 4, 2, rules, 4)
        assertValid(atEdge, 4)
        assertEquals(0, atEdge.at("ram").x, "a card widened at the right edge shifts left to stay inside")
    }

    @Test fun `every widget can be resized to every size in every direction`() {
        val state = DashboardState.fromWidgets(WidgetCatalog.all.map { it.id })
        DashboardGrid.COLUMN_STEPS.forEach { cols ->
            val layout = state.layoutFor(cols)
            layout.forEach { w ->
                val rules = WidgetCatalog.rulesOrDefault(w.id)
                for (width in 1..cols + 1) for (height in 1..rules.max.h + 1) {
                    val out = DashboardGrid.resize(layout, w.id, width, height, rules, cols)
                    assertValid(out, cols)
                    val r = out.at(w.id)
                    assertTrue(r.w in rules.min.w.coerceAtMost(cols)..rules.max.w.coerceAtMost(cols) && r.h in rules.min.h..rules.max.h, "$r outside $rules")
                }
            }
        }
    }

    // ------------------------------------------------------------------ add / remove / normalize

    @Test fun `a new widget goes to the first free place`() {
        val withHole = listOf(item("cpu", 0, 0), item("spotify", 0, 2, 4, 4))
        val out = DashboardGrid.add(withHole, "ram", Span(2, 2), 4)
        assertEquals(2 to 0, out.at("ram").let { it.x to it.y })
        val full = DashboardGrid.add(out, "net", Span(4, 2), 4)
        assertEquals(0 to 6, full.at("net").let { it.x to it.y })
        assertValid(full, 4)
    }

    @Test fun `removing a widget closes the gap`() {
        val out = DashboardGrid.remove(phone, "cpu", 4)
        assertValid(out, 4)
        assertEquals(0, out.at("gpu").y)
        assertEquals(4, out.size)
    }

    @Test fun `normalize repairs overlaps, out of grid items, unknown ids and duplicates`() {
        val broken = listOf(item("cpu", 0, 0), item("ram", 1, 1), item("gpu", 3, 0), item("nope", 0, 0), item("cpu", 2, 2))
        val out = DashboardGrid.normalize(broken, 4, WidgetCatalog::rulesOf)
        assertValid(out, 4)
        assertEquals(listOf("cpu", "ram", "gpu"), out.map { it.id }.sorted().let { listOf("cpu", "ram", "gpu").filter { id -> id in it } })
        assertEquals(3, out.size)
    }

    @Test fun `random edits never overlap or lose widgets`() {
        val rnd = Random(42)
        val ids = WidgetCatalog.all.map { it.id }
        DashboardGrid.COLUMN_STEPS.forEach { cols ->
            var layout = DashboardState.fromWidgets(ids).layoutFor(cols)
            repeat(2000) {
                val w = layout[rnd.nextInt(layout.size)]
                layout = if (rnd.nextBoolean()) DashboardGrid.move(layout, w.id, rnd.nextInt(-1, cols + 1), rnd.nextInt(-1, DashboardGrid.bottom(layout) + 2), cols)
                else DashboardGrid.resize(layout, w.id, rnd.nextInt(1, cols + 2), rnd.nextInt(1, 9), WidgetCatalog.rulesOrDefault(w.id), cols)
                assertValid(layout, cols)
                assertEquals(ids.size, layout.size)
                assertEquals(layout, DashboardGrid.compact(layout, cols), "layout must stay compacted")
            }
        }
    }

    @Test fun `stays fast with many widgets`() {
        val many = (0 until 300).map { GridItem("w$it", 0, 0, 1 + it % 3, 1 + it % 4) }
        val start = System.nanoTime()
        var layout = DashboardGrid.normalize(many, 12) { any }
        assertValid(layout, 12)
        repeat(200) { i -> layout = DashboardGrid.move(layout, "w${i % 300}", i % 10, (i * 7) % 40, 12) }
        val ms = (System.nanoTime() - start) / 1_000_000
        assertValid(layout, 12)
        // A drag recomputes the preview only when the target cell changes; one step must take well under a frame.
        assertTrue(ms < 2000, "200 moves of 300 widgets took $ms ms")
    }

    // ------------------------------------------------------------------ saved state

    @Test fun `layouts are saved per column count and restored exactly`() {
        var s = DashboardState.fromWidgets(listOf("cpu", "ram", "gpu", "disk", "spotify"))
        val phoneLayout = DashboardGrid.move(s.layoutFor(4), "spotify", 0, 0, 4)
        s = s.withLayout(4, phoneLayout)
        val tablet = DashboardGrid.resize(s.layoutFor(8), "cpu", 4, 3, WidgetCatalog.rulesOrDefault("cpu"), 8)
        s = s.withLayout(8, tablet).withOptions("cpu", WidgetOptions(sparkline = false))

        val json = ActionJson.json.encodeToString(DashboardState.serializer(), s)
        val back = ActionJson.json.decodeFromString(DashboardState.serializer(), json)
        assertEquals(s, back)
        assertEquals(phoneLayout, back.layoutFor(4))
        assertEquals(tablet, back.layoutFor(8))
        assertEquals(false, back.optionsOf("cpu").sparkline)
    }

    @Test fun `adding and removing affects every saved layout but keeps options`() {
        var s = DashboardState.fromWidgets(listOf("cpu", "ram"))
        s = s.withLayout(8, s.layoutFor(8)).withOptions("network", WidgetOptions(sparkline = false))
        s = s.add("network", Span(4, 3), 8)
        assertTrue(s.layouts.values.all { l -> l.any { it.id == "network" } })
        DashboardGrid.COLUMN_STEPS.forEach { assertValid(s.layoutFor(it), it) }
        s = s.remove("network")
        assertTrue(s.layouts.values.none { l -> l.any { it.id == "network" } })
        assertEquals(false, s.optionsOf("network").sparkline, "removal is only from the dashboard")
        assertEquals(listOf("cpu", "ram"), s.widgetIds)
    }

    @Test fun `every catalog widget has consistent size rules`() {
        WidgetCatalog.all.forEach { w ->
            assertTrue(w.rules.presets.isNotEmpty())
            assertTrue(w.rules.presets.all { it.w in w.rules.min.w..w.rules.max.w && it.h in w.rules.min.h..w.rules.max.h }, w.id)
            assertTrue(w.rules.min.w <= DashboardState.BASE_COLUMNS, "${w.id} must fit on a phone")
        }
        assertEquals(WidgetCatalog.all.size, WidgetCatalog.all.map { it.id }.toSet().size)
    }
}
