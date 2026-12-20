import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Dashboard
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.test.*
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.platform.Font
import androidx.compose.ui.unit.dp
import com.pcc.app.data.ThemeMode
import com.pcc.app.features.home.ClockCard
import com.pcc.app.features.home.CountryPickerDialog
import com.pcc.app.features.home.Fixture
import com.pcc.app.features.home.HoloMapCard
import com.pcc.app.features.home.MapStatus
import com.pcc.app.features.home.MapViewState
import com.pcc.app.ui.components.AppBackdrop
import com.pcc.app.ui.components.MixerLevels
import com.pcc.app.ui.components.MixerMeter
import com.pcc.app.ui.components.WaveMeter
import com.pcc.app.features.home.FitToCell
import androidx.compose.ui.platform.testTag
import com.pcc.app.ui.components.HudTab
import com.pcc.app.ui.components.HudTopBar
import com.pcc.app.ui.components.LocalLiveClocks
import com.pcc.app.ui.theme.HudType
import com.pcc.app.ui.theme.PccTheme
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.dashboard.DashboardState
import com.pcc.core.geo.CountryOutlines
import java.io.File
import javax.imageio.ImageIO
import kotlin.math.abs
import kotlin.test.Test
import kotlin.test.assertTrue

/** Holographic restyling: map, clock, top bar and the default tablet layout. Screenshots go to build/shots. */
@OptIn(ExperimentalTestApi::class)
class HoloUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }
    private val outlines = File("../app/src/main/assets/geo/countries.txt").readLines()
    private val italy = CountryOutlines.find(outlines.asSequence(), "IT")!!

    init {
        val dir = File("../app/src/main/res/font")
        HudType.family = FontFamily(
            Font(File(dir, "chakra_petch_medium.ttf"), FontWeight.Medium),
            Font(File(dir, "chakra_petch_semibold.ttf"), FontWeight.SemiBold),
            Font(File(dir, "chakra_petch_bold.ttf"), FontWeight.Bold),
        )
    }

    private fun ComposeUiTest.shot(name: String) {
        waitForIdle()
        val roots = onAllNodes(isRoot())
        ImageIO.write(roots[roots.fetchSemanticsNodes().size - 1].captureToImage().toAwtImage(), "png", File(out, "$name.png"))
    }

    /** Dark theme, animations off and clocks frozen, so screenshots are stable. */
    @Composable
    private fun Holo(content: @Composable () -> Unit) = PccTheme(ThemeMode.DARK, "#8555F2", effects = false) {
        CompositionLocalProvider(LocalLiveClocks provides false) {
            Box(Modifier.fillMaxSize()) { AppBackdrop(); content() }
        }
    }

    private val sample = MapViewState("IT", "Italia", "Toscana", "Firenze", 43.77, 11.26, MapStatus.LIVE, "Aggiornata 5 min fa")

    @Test fun `large map shows the country, place and actions, without coordinates`() = runDesktopComposeUiTest(width = 1000, height = 520) {
        var refreshed = 0; var picked = 0
        setContent { Holo { HoloMapCard(sample, italy, large = true, onRefresh = { refreshed++ }, onChooseCountry = { picked++ }, onAutomatic = null, onGrant = null,
            modifier = Modifier.fillMaxSize().padding(16.dp)) } }
        onNodeWithText("Italia").assertExists()
        onNodeWithText("Firenze, Toscana").assertExists()
        onNodeWithText("43,77° N · 11,26° E").assertDoesNotExist()
        onNodeWithText("Posizione rilevata").assertExists()
        onNodeWithContentDescription("Mappa di Italia").assertExists()
        onNodeWithText("Aggiorna").performClick()
        onNodeWithText("Scegli paese").performClick()
        assertTrue(refreshed == 1 && picked == 1)
        shot("20-map-large")
    }

    @Test fun `compact map, manual country, missing permission and no country`() = runDesktopComposeUiTest(width = 460, height = 1200) {
        val manual = sample.copy(status = MapStatus.MANUAL, detail = "Posizione automatica disattivata.")
        var automatic = 0; var grant = 0
        val france = CountryOutlines.find(outlines.asSequence(), "FR")!!
        setContent { Holo { Column(Modifier.padding(16.dp)) {
            HoloMapCard(manual, italy, large = false, onRefresh = {}, onChooseCountry = {}, onAutomatic = { automatic++ }, onGrant = null, modifier = Modifier.fillMaxWidth().height(360.dp))
            HoloMapCard(MapViewState("FR", "Francia", status = MapStatus.LAST_KNOWN, detail = "Ultima posizione 3 h fa"), france, large = false,
                onRefresh = {}, onChooseCountry = {}, onAutomatic = null, onGrant = { grant++ }, modifier = Modifier.fillMaxWidth().height(360.dp).padding(top = 12.dp))
            HoloMapCard(MapViewState(), null, large = false, onRefresh = {}, onChooseCountry = {}, onAutomatic = null, onGrant = null,
                modifier = Modifier.fillMaxWidth().height(300.dp).padding(top = 12.dp))
        } } }
        onNodeWithText("Impostata manualmente").assertExists()
        onNodeWithText("Torna alla posizione automatica").performClick()
        onNodeWithContentDescription("Consenti la posizione").performClick()
        assertTrue(automatic == 1 && grant == 1)
        onNodeWithText("Ultima posizione nota").assertExists()
        onNodeWithText("Nessun paese").assertExists()
        onNodeWithContentDescription("Mappa di nessun paese").assertExists()
        shot("21-map-compact-states")
    }

    @Test fun `country picker filters by Italian name`() = runDesktopComposeUiTest(width = 600, height = 800) {
        val countries = CountryOutlines.codes(outlines.asSequence()).map { it to com.pcc.core.geo.GeoPolicy.countryName(it) }.sortedBy { it.second }
        var chosen: String? = null
        setContent { Holo { CountryPickerDialog(countries, "IT", onPick = { chosen = it }, onDismiss = {}) } }
        onNode(hasSetTextAction()).performTextInput("fran")
        onNodeWithText("Francia").assertExists().performClick()
        assertTrue(chosen == "FR")
        onNodeWithText("Italia").assertDoesNotExist()
        shot("22-country-picker")
    }

    @Test fun `top bar and clock`() = runDesktopComposeUiTest(width = 1280, height = 420) {
        val tabs = listOf(HudTab("home", "Home", Icons.Rounded.Home), HudTab("workspace", "Sezioni", Icons.Rounded.Dashboard),
            HudTab("auroraos", "Aurora OS", Icons.Rounded.AutoAwesome), HudTab("settings", "Impostazioni", Icons.Rounded.Settings))
        val selected = mutableStateOf("home")
        setContent { Holo { Column {
            HudTopBar(tabs, selected.value, { selected.value = it }, "DESKTOP-PC01", "online", Tokens.ok,
                weather = com.pcc.core.weather.WeatherNow(17.6, 2, isDay = true, place = "Firenze"))
            Row(Modifier.padding(16.dp)) {
                ClockCard("Firenze, Italia", Modifier.width(300.dp).height(280.dp))
                ClockCard("Firenze, Italia", Modifier.padding(start = 16.dp).width(200.dp).height(180.dp))
            }
        } } }
        onNodeWithText("PC CONTROL CENTER").assertExists()
        onNodeWithText("18°", useUnmergedTree = true).assertExists()
        onNodeWithText("POCO NUVOLOSO · FIRENZE", useUnmergedTree = true).assertExists()
        onNodeWithText("SEZIONI").performClick()
        assertTrue(selected.value == "workspace")
        onAllNodesWithText("Firenze, Italia").assertCountEquals(1) // the small clock shows it as a caption (uppercase)
        shot("23-topbar-clock")
    }

    @Test fun `default tablet dashboard puts the map in the middle, larger than the rest`() = runDesktopComposeUiTest(width = 1300, height = 1500) {
        val state = mutableStateOf(DashboardState.defaults())
        setContent { Fixture(state, mutableStateOf(false), mutableListOf()) }
        waitForIdle(); mainClock.advanceTimeBy(1000)
        fun b(id: String) = onNodeWithTag("w-$id", useUnmergedTree = true).fetchSemanticsNode().boundsInRoot
        val root = onRoot().fetchSemanticsNode().boundsInRoot
        val map = b("map")
        assertTrue(abs(map.center.x - root.center.x) < 40f, "map not centered: $map in $root")
        DashboardState.PHONE_ORDER.filter { it != "map" }.forEach { id -> assertTrue(b(id).width * b(id).height < map.width * map.height, "$id larger than the map") }
        // Symmetric columns: clock/Spotify on the left, hardware on the right, both 3 cells wide.
        assertTrue(abs(b("clock").width - b("cpu").width) < 1f)
        shot("24-default-tablet-dashboard")
    }

    @Test fun `mixer meters show level, peak and the recent wave`() = runDesktopComposeUiTest(width = 360, height = 260) {
        val levels = MixerLevels(listOf("gaming", "chat"))
        repeat(40) { k -> levels.push(mapOf("gaming" to (0.2f + 0.6f * ((k % 8) / 8f)), "chat" to 0.1f), now = k * 80L) }
        setContent { Holo { Row(Modifier.padding(16.dp)) {
            MixerMeter(levels, "gaming", Tokens.cyan, muted = false, modifier = Modifier.width(10.dp).height(200.dp))
            MixerMeter(levels, "chat", Tokens.violet, muted = true, modifier = Modifier.padding(start = 12.dp).width(10.dp).height(200.dp))
            WaveMeter(levels, "gaming", Tokens.cyan, muted = false, modifier = Modifier.padding(start = 16.dp).width(240.dp).height(40.dp))
        } } }
        assertTrue(levels.level("gaming") > 0.2f && levels.peak("gaming") >= levels.level("gaming"))
        levels.push(emptyMap(), now = 40 * 80L)
        assertTrue(levels.level("gaming") < levels.peak("gaming"), "the bar falls while the peak holds")
        assertTrue(levels.history("gaming").last() == 0f)
        shot("25-mixer-meters")
    }

    @Test fun `a widget taller than its cell is scaled to fit instead of scrolling`() = runDesktopComposeUiTest(width = 400, height = 400) {
        setContent { Holo { Box(Modifier.padding(20.dp).width(200.dp).height(120.dp)) {
            FitToCell { Column(Modifier.testTag("tall")) { repeat(5) { Box(Modifier.fillMaxWidth().height(40.dp)) } } }
        } } }
        waitForIdle(); mainClock.advanceTimeBy(500); waitForIdle()
        val cell = onRoot().fetchSemanticsNode().boundsInRoot
        val tall = onNodeWithTag("tall").fetchSemanticsNode().boundsInRoot
        // 200 dp of content shown in a 120 dp cell: scaled to 0.6, fully inside the cell.
        assertTrue(tall.height <= 120f * density.density + 2, "content not scaled: $tall in $cell")
        assertTrue(tall.height >= 110f * density.density, "content scaled too much: $tall")
    }
}
