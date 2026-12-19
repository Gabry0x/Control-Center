import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.test.*
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.pcc.app.data.ThemeMode
import com.pcc.app.features.settings.ButtonKind
import com.pcc.app.features.settings.RowDivider
import com.pcc.app.features.settings.SectionKind
import com.pcc.app.features.settings.SettingStatus
import com.pcc.app.features.settings.SettingsAccountRow
import com.pcc.app.features.settings.SettingsButton
import com.pcc.app.features.settings.SettingsCatalog
import com.pcc.app.features.settings.SettingsChoiceRow
import com.pcc.app.features.settings.SettingsEntry
import com.pcc.app.features.settings.SettingsHome
import com.pcc.app.features.settings.SettingsLayout
import com.pcc.app.features.settings.SettingsNote
import com.pcc.app.features.settings.SettingsPage
import com.pcc.app.features.settings.SettingsPageScaffold
import com.pcc.app.features.settings.SettingsSection
import com.pcc.app.features.settings.SettingsSummary
import com.pcc.app.features.settings.SettingsSwitchRow
import com.pcc.app.features.settings.SettingsTool
import com.pcc.app.features.settings.SettingsValueRow
import com.pcc.app.features.settings.Tone
import com.pcc.app.ui.components.AppBackdrop
import com.pcc.app.ui.components.LocalLiveClocks
import com.pcc.app.ui.theme.PccTheme
import java.io.File
import javax.imageio.ImageIO
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/** Settings (2.11.2): main list, search, a page with base and advanced settings, tablet layout. Screenshots in build/shots. */
@OptIn(ExperimentalTestApi::class)
class SettingsUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }

    private fun ComposeUiTest.shot(name: String) {
        waitForIdle()
        val roots = onAllNodes(isRoot())
        ImageIO.write(roots[roots.fetchSemanticsNodes().size - 1].captureToImage().toAwtImage(), "png", File(out, "$name.png"))
    }

    @Composable
    private fun Frame(w: Dp = 390.dp, h: Dp = 844.dp, content: @Composable () -> Unit) = PccTheme(ThemeMode.DARK, "#8555F2", effects = false) {
        CompositionLocalProvider(LocalLiveClocks provides false) {
            Box(Modifier.size(w, h)) { AppBackdrop(); content() }
        }
    }

    private val summary = SettingsSummary(
        text = mapOf(
            SettingsPage.BRAIN to "ChatGPT, poi Gemini, poi FreeLLMAPI",
            SettingsPage.VOICE to "Elsa più decisa · «Aurora, svegliati»",
            SettingsPage.PERMISSIONS to "Chiede prima",
            SettingsPage.MEMORY to "G:\\Il mio Drive\\Aurora",
            SettingsPage.UPDATES to "App 2.11.2",
        ),
        accountsBadge = "1 da controllare",
    )

    @Composable
    private fun Home(query: String, onQuery: (String) -> Unit, onOpen: (SettingsEntry) -> Unit, selected: SettingsPage? = null) =
        SettingsHome(summary, query, onQuery, onOpen, selected) {
            SettingsSwitchRow("Aurora attiva", "Il PC risponde alle tue richieste", true, {})
            RowDivider()
            SettingsSwitchRow("Risposte ad alta voce", "Aurora legge le risposte su questo dispositivo", true, {})
        }

    /** A page like Cervello, with the kit's rows (the real one reads the PC). */
    @Composable
    private fun BrainLike(advanced: Boolean, onToggle: () -> Unit, onBack: (() -> Unit)?) {
        var style by remember { mutableStateOf(1) }
        SettingsPageScaffold(SettingsPage.BRAIN, onBack, advanced, onToggle, advancedCount = 12,
            advanced = {
                SettingsSection("Modelli", SectionKind.ADVANCED) {
                    SettingsValueRow("Modello", "gemini-flash-latest"); RowDivider(); SettingsValueRow("Tempo massimo di risposta", "50 s")
                }
            },
        ) {
            SettingsSection("Ordine dei motori") {
                SettingsNote("Aurora prova i motori in quest'ordine. Se uno è esaurito o lento passa da sola al successivo.")
                SettingsAccountRow("1", "ChatGPT", "Il tuo piano", SettingStatus("Pronto", Tone.OK), step = true)
                RowDivider()
                SettingsAccountRow("2", "Gemini", "Chiave gratuita di Google AI Studio", SettingStatus("Pronto", Tone.OK), step = true)
                RowDivider()
                SettingsAccountRow("3", "FreeLLMAPI", "Riserva gratuita, anche in parallelo", SettingStatus("Manca la chiave", Tone.WARN), step = true)
                RowDivider()
                SettingsButton("Prova i motori", {}, ButtonKind.PLAIN)
            }
            SettingsSection("Come risponde") {
                SettingsChoiceRow("Stile di risposta", "Rapida usa modelli leggeri, Accurata ragiona di più", listOf("Rapida", "Equilibrata", "Accurata"), style, { style = it })
                RowDivider()
                SettingsSwitchRow("Comandi comuni senza AI", "Luci, volume, app, musica: subito, senza consumare richieste", true, {})
            }
        }
    }

    @Test
    fun searchFindsSettingsWithoutAccents() {
        assertEquals(SettingsPage.ACCOUNTS, SettingsCatalog.search("spotify").first().page)
        assertTrue(SettingsCatalog.search("perche").isEmpty())
        assertEquals("Cosa può fare", SettingsCatalog.search("cosa puo").first().page?.title)
        assertTrue(SettingsCatalog.search("timeout").all { it.advanced })
        assertEquals(SettingsTool.SMART_HOME, SettingsCatalog.search("telecomandi").first().tool)
        assertTrue(SettingsCatalog.search("   ").isEmpty())
        // Every page but the main list can be found.
        SettingsPage.entries.filter { it != SettingsPage.HOME }.forEach { p -> assertTrue(SettingsCatalog.entries.any { it.page == p }, "$p") }
    }

    @Test
    fun homeListsGroupsAndOpensPages() = runComposeUiTest {
        var opened: SettingsEntry? = null
        setContent { Frame { Home("", {}, { opened = it }) } }
        listOf("RAPIDE", "COLLEGAMENTI", "AURORA", "APP").forEach { onNodeWithText(it).assertExists() }
        onNodeWithText("1 da controllare").assertExists()
        onNodeWithText("ChatGPT, poi Gemini, poi FreeLLMAPI").assertExists()
        shot("40-settings-home")
        onNodeWithText("Cervello").performScrollTo().performClick()
        assertEquals(SettingsPage.BRAIN, opened?.page)
    }

    @Test
    fun searchShowsWhereEachSettingLives() = runComposeUiTest {
        var query by mutableStateOf("")
        var opened: SettingsEntry? = null
        setContent { Frame { Home(query, { query = it }, { opened = it }) } }
        onNodeWithText("Cerca: voce, Spotify, chiave…").performTextInput("chiave")
        onNodeWithText("RISULTATI", substring = true).assertExists()
        onNodeWithText("Aurora › Cervello", substring = true).assertExists()
        shot("41-settings-search")
        onAllNodesWithText("Chiave API")[0].performClick()
        assertEquals(SettingsPage.BRAIN, opened?.page)
        query = "zzz"
        onNodeWithText("Nessuna impostazione trovata", substring = true).assertExists()
    }

    @Test
    fun advancedSettingsStayHiddenUntilAsked() = runComposeUiTest {
        var advanced by mutableStateOf(false)
        setContent { Frame { BrainLike(advanced, { advanced = !advanced }, onBack = {}) } }
        onNodeWithText("Ordine dei motori".uppercase()).assertExists()
        onNodeWithText("Manca la chiave", useUnmergedTree = true).assertExists()
        onNodeWithText("gemini-flash-latest").assertDoesNotExist()
        shot("42-settings-brain")
        onNodeWithText("Mostra le impostazioni avanzate (12)").performScrollTo().performClick()
        onNodeWithText("gemini-flash-latest").performScrollTo().assertExists()
        onNodeWithText("Nascondi le impostazioni avanzate").assertExists()
        shot("43-settings-brain-advanced")
    }

    @Test
    fun tabletShowsListAndPageSideBySide() = runComposeUiTest {
        setContent {
            Frame(1180.dp, 800.dp) {
                SettingsLayout(wide = true, showDetail = true,
                    list = { Home("", {}, {}, selected = SettingsPage.BRAIN) },
                    detail = { BrainLike(false, {}, onBack = null) })
            }
        }
        onNodeWithText("Impostazioni").assertExists()
        onNodeWithText("Quale AI risponde e come").assertExists()
        onNodeWithContentDescription("Indietro").assertDoesNotExist()
        shot("44-settings-tablet")
    }
}
