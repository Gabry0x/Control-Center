import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.test.*
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.dp
import com.pcc.app.features.home.Fixture
import com.pcc.app.features.home.recompositions
import com.pcc.core.dashboard.DashboardGrid
import com.pcc.core.dashboard.DashboardState
import com.pcc.core.dashboard.GridItem
import java.io.File
import javax.imageio.ImageIO
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

@OptIn(ExperimentalTestApi::class)
class DashboardUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }
    private val default = listOf("cpu", "ram", "gpu", "disk", "spotify", "shortcuts", "quick", "apps", "network", "sonar")

    private fun ComposeUiTest.shot(name: String) {
        waitForIdle()
        // With a sheet open there are two roots (screen and popup): capture the topmost.
        val roots = onAllNodes(isRoot())
        val top = roots.fetchSemanticsNodes().size - 1
        ImageIO.write(roots[top].captureToImage().toAwtImage(), "png", File(out, "$name.png"))
    }

    private fun ComposeUiTest.bounds(id: String): Rect = onNodeWithTag("w-$id", useUnmergedTree = true).fetchSemanticsNode().boundsInRoot

    private fun ComposeUiTest.assertNoOverlap(ids: List<String>) {
        val r = ids.map { it to bounds(it) }
        for (i in r.indices) for (j in i + 1 until r.size) {
            val a = r[i].second; val b = r[j].second
            val inter = a.intersect(b)
            assertTrue(inter.width <= 1f || inter.height <= 1f, "${r[i].first} overlaps ${r[j].first}: $a $b")
        }
    }

    @Test fun `phone layout, edit mode, drag swap, resize and persistence`() = runDesktopComposeUiTest(width = 400, height = 1600) {
        val state = mutableStateOf(DashboardState.fromWidgets(default))
        val editing = mutableStateOf(false)
        val commits = mutableListOf<Int>()
        setContent { Fixture(state, editing, commits) }
        waitForIdle(); mainClock.advanceTimeBy(1000)
        shot("01-phone-normal")
        val cpu0 = bounds("cpu"); val ram0 = bounds("ram")
        assertTrue(ram0.left > cpu0.right - 1, "ram right of cpu")
        assertEquals(cpu0.top, ram0.top, 0.5f)
        assertNoOverlap(default)

        // Long press on a widget enters edit mode.
        onNodeWithTag("w-gpu", useUnmergedTree = true).performTouchInput { longClick(center) }
        waitForIdle(); mainClock.advanceTimeBy(500)
        assertTrue(editing.value, "long press enters edit mode")
        shot("02-phone-edit")

        // Drag CPU's move handle onto RAM: they swap.
        val handle = onAllNodesWithContentDescription("Sposta", useUnmergedTree = true)[0]
        handle.performTouchInput {
            down(center)
            repeat(20) { moveBy(Offset((ram0.left - cpu0.left) / 20f, 0f)) ; advanceEventTime(16) }
        }
        mainClock.advanceTimeBy(300)
        shot("03-phone-dragging")
        handle.performTouchInput { up() }
        waitForIdle(); mainClock.advanceTimeBy(1500)
        val l = state.value.layoutFor(4).associateBy { it.id }
        assertEquals(2, l.getValue("cpu").x); assertEquals(0, l.getValue("ram").x)
        assertEquals(1, commits.size, "one save per drop")
        assertTrue(bounds("cpu").left > bounds("ram").left, "UI shows the swap")
        assertNoOverlap(default)

        // Resize CPU wider and taller with the corner handle: neighbours move.
        val corner = onAllNodesWithContentDescription("Ridimensiona", useUnmergedTree = true)[0]
        val cell = bounds("cpu").width / 2
        corner.performTouchInput { down(center); repeat(20) { moveBy(Offset(-cell * 2 / 20f, cell * 1.2f / 20f)); advanceEventTime(16) } }
        mainClock.advanceTimeBy(400)
        shot("04-phone-resizing")
        corner.performTouchInput { up() }
        waitForIdle(); mainClock.advanceTimeBy(1500)
        // Corner dragged left: narrower is not allowed below min (2), taller is.
        val c = state.value.layoutFor(4).first { it.id == "cpu" }
        assertEquals(2, c.w); assertTrue(c.h >= 3, "taller: $c")
        assertNoOverlap(default)

        // Right edge: widen to the full row.
        val right = onAllNodesWithContentDescription("Ridimensiona larghezza", useUnmergedTree = true)[0]
        right.performTouchInput { down(center); repeat(10) { moveBy(Offset(-cell * 2.2f / 10f, 0f)); advanceEventTime(16) }; up() }
        waitForIdle(); mainClock.advanceTimeBy(1500)
        // cpu is at x=2 so widening goes to the right edge only; the engine shifts it left to fit 4 columns.
        val bottomEdge = onAllNodesWithContentDescription("Ridimensiona altezza", useUnmergedTree = true)[0]
        bottomEdge.performTouchInput { down(center); repeat(10) { moveBy(Offset(0f, -cell * 1.1f / 10f)); advanceEventTime(16) }; up() }
        waitForIdle(); mainClock.advanceTimeBy(1500)
        assertTrue(DashboardGrid.isValid(state.value.layoutFor(4), 4))
        assertNoOverlap(default)

        // Saved state restores exactly in a fresh composition.
        val json = com.pcc.core.model.ActionJson.json.encodeToString(DashboardState.serializer(), state.value)
        val restored = com.pcc.core.model.ActionJson.json.decodeFromString(DashboardState.serializer(), json)
        assertEquals(state.value.layoutFor(4), restored.layoutFor(4))

        // Leaving edit mode removes the controls.
        editing.value = false
        waitForIdle(); mainClock.advanceTimeBy(800)
        onAllNodesWithContentDescription("Sposta", useUnmergedTree = true).assertCountEquals(0)
        shot("05-phone-after-edit")
    }

    @Test fun `remove and add from library`() = runDesktopComposeUiTest(width = 400, height = 1700) {
        val state = mutableStateOf(DashboardState.fromWidgets(default))
        val editing = mutableStateOf(true)
        val library = mutableStateOf(false)
        setContent { Fixture(state, editing, mutableListOf(), library) }
        waitForIdle(); mainClock.advanceTimeBy(800)
        onAllNodesWithContentDescription("Rimuovi dalla dashboard", useUnmergedTree = true)[0].performClick()
        waitForIdle(); mainClock.advanceTimeBy(1200)
        assertTrue("cpu" !in state.value.widgetIds)
        onAllNodesWithTag("w-cpu", useUnmergedTree = true).assertCountEquals(0)
        assertNoOverlap(default - "cpu")
        library.value = true
        waitForIdle(); mainClock.advanceTimeBy(800)
        shot("06-library")
        onAllNodesWithText("Aggiungi", useUnmergedTree = true)[0].performClick()
        waitForIdle(); mainClock.advanceTimeBy(1500)
        assertTrue(state.value.widgetIds.size == default.size, "${state.value.widgetIds}")
        assertTrue(DashboardGrid.isValid(state.value.layoutFor(4), 4))
        shot("07-after-add")
    }

    @Test fun `window resize reflows without overlap at every width`() {
        listOf(360, 640, 900, 1300, 1920).forEach { w ->
            runDesktopComposeUiTest(width = w, height = 1400) {
                val state = mutableStateOf(DashboardState.fromWidgets(default))
                setContent { Fixture(state, mutableStateOf(false), mutableListOf()) }
                waitForIdle(); mainClock.advanceTimeBy(1000)
                assertNoOverlap(default)
                val root = onRoot().fetchSemanticsNode().boundsInRoot
                default.forEach { id -> val b = bounds(id); assertTrue(b.left >= 0f && b.right <= root.right + 0.5f, "$id outside at $w: $b") }
                shot("10-width-$w")
            }
        }
    }

    @Test fun `drag recomposes other widgets only when the target cell changes`() = runDesktopComposeUiTest(width = 1300, height = 1400) {
        // Many widgets: all 16 from the catalog.
        val all = com.pcc.core.dashboard.WidgetCatalog.all.map { it.id }
        val state = mutableStateOf(DashboardState.fromWidgets(all))
        val editing = mutableStateOf(true)
        setContent { Fixture(state, editing, mutableListOf()) }
        waitForIdle(); mainClock.advanceTimeBy(1000)
        recompositions.clear()
        val handle = onAllNodesWithContentDescription("Sposta", useUnmergedTree = true)[0]
        val t0 = System.nanoTime()
        handle.performTouchInput { down(center); repeat(120) { moveBy(Offset(2f, 1f)); advanceEventTime(8) }; up() }
        waitForIdle(); mainClock.advanceTimeBy(1500)
        val ms = (System.nanoTime() - t0) / 1e6
        val maxOther = recompositions.filterKeys { it != all[0] }.values.maxOrNull() ?: 0
        println("drag of 120 events with ${all.size} widgets: $ms ms, recompositions=$recompositions")
        assertTrue(maxOther < 20, "other widgets recomposed $maxOther times for 120 pointer events")
        assertNoOverlap(all)
        shot("11-many-widgets-edit")
    }
}

@OptIn(ExperimentalTestApi::class)
fun runDesktopComposeUiTest(width: Int, height: Int, block: ComposeUiTest.() -> Unit) =
    androidx.compose.ui.test.runDesktopComposeUiTest(width, height) { block() }
