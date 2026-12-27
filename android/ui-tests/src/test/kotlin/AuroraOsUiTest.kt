import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Button
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.test.*
import androidx.compose.ui.unit.dp
import com.pcc.app.data.ThemeMode
import com.pcc.app.ui.components.AppBackdrop
import com.pcc.app.ui.components.LocalOsActions
import com.pcc.app.ui.components.OsActionBar
import com.pcc.app.ui.components.OsActionSlot
import com.pcc.app.ui.components.OsActions
import com.pcc.app.ui.components.OsCommandBar
import com.pcc.app.ui.components.OsModule
import com.pcc.app.ui.components.OsModuleHeader
import com.pcc.app.ui.components.OsPill
import com.pcc.app.ui.components.OsSideMenu
import com.pcc.app.ui.components.OsStatus
import com.pcc.app.ui.components.OsTiles
import com.pcc.app.ui.components.OsToday
import com.pcc.app.ui.components.OsTodayCard
import com.pcc.app.ui.theme.PccTheme
import com.pcc.app.ui.theme.Tokens
import java.io.File
import javax.imageio.ImageIO
import kotlin.test.Test
import kotlin.test.assertEquals

@OptIn(ExperimentalTestApi::class)
class AuroraOsUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }

    private fun ComposeUiTest.shot(name: String) =
        ImageIO.write(onRoot().captureToImage().toAwtImage(), "png", File(out, "$name.png"))

    private fun status(m: OsModule) = when (m) {
        OsModule.FRIGO -> OsStatus("2 in scadenza", true)
        OsModule.MEMORIA -> OsStatus("2 cose da rivedere", true)
        OsModule.AMBIENTI -> OsStatus("3 ambienti salvati")
        OsModule.FILE -> OsStatus("3 cartelle autorizzate")
        OsModule.DOCUMENTI -> OsStatus("Modello sul PC pronto")
        OsModule.PROGETTI -> OsStatus("1 attività da fare oggi", true)
        OsModule.LEZIONI -> OsStatus("Spiegate da Aurora")
        OsModule.CIRCUITI -> OsStatus("2 circuiti")
        OsModule.PIANI -> OsStatus("oggi 15:00 · Indice")
    }

    private val today = listOf(
        OsToday("Mozzarella, Yogurt", "in scadenza", Tokens.warn, OsModule.FRIGO),
        OsToday("Tesina reti: scrivere l'introduzione", "in ritardo", Tokens.danger, OsModule.PROGETTI),
    )

    private fun ComposeUiTest.dark(width: Int, height: Int, content: @androidx.compose.runtime.Composable () -> Unit) = setContent {
        PccTheme(ThemeMode.DARK, "#8555F2", effects = false) {
            CompositionLocalProvider(LocalContentColor provides MaterialTheme.colorScheme.onBackground) {
                Box(Modifier.size(width.dp, height.dp)) { AppBackdrop(); content() }
            }
        }
    }

    @Test
    fun hubShowsEveryModuleAndOpensTheTappedOne() = runDesktopComposeUiTest(390, 780) {
        var opened: OsModule? = null
        dark(390, 780) {
            Column(Modifier.fillMaxSize().padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Row { Text("Aurora OS", style = MaterialTheme.typography.headlineMedium, modifier = Modifier.weight(1f)); OsPill(true) }
                OsCommandBar("", false, {}, {}, {})
                OsTodayCard(today) { opened = it }
                OsTiles(2, ::status) { opened = it }
            }
        }
        OsModule.shown.forEach { onNodeWithText(it.label).assertIsDisplayed() }
        shot("aurora-os-hub")
        onNodeWithText("Circuiti").performClick()
        assertEquals(OsModule.CIRCUITI, opened)
        onNodeWithText("Mozzarella, Yogurt").performClick()
        assertEquals(OsModule.FRIGO, opened)
    }

    @Test
    fun moduleActionsGoToTheBarAndFollowThePage() = runDesktopComposeUiTest(390, 780) {
        var page by mutableStateOf(true)
        var label by mutableStateOf("Scansiona confezione")
        var backs = 0
        dark(390, 780) {
            val slot = remember { OsActionSlot() }
            Column(Modifier.fillMaxSize().padding(16.dp)) {
                OsModuleHeader(OsModule.FRIGO, status(OsModule.FRIGO), online = true, onBack = { backs++ })
                Column(Modifier.weight(1f)) {
                    CompositionLocalProvider(LocalOsActions provides slot) {
                        if (page) OsActions { Button(onClick = {}, modifier = Modifier.weight(1f)) { Text(label) } }
                    }
                }
                OsActionBar(slot)
            }
        }
        onNodeWithText("Scansiona confezione").assertIsDisplayed()
        shot("aurora-os-modulo")
        label = "Aggiorna"
        onNodeWithText("Aggiorna").assertIsDisplayed()
        page = false
        onNodeWithText("Aggiorna").assertDoesNotExist()
        onNodeWithContentDescription("Torna ad Aurora OS").performClick()
        assertEquals(1, backs)
    }

    @Test
    fun sideMenuOnWideScreens() = runDesktopComposeUiTest(1180, 760) {
        var selected by mutableStateOf(0)
        dark(1180, 760) {
            Row(Modifier.fillMaxSize()) {
                OsSideMenu(selected, true, ::status) { selected = it }
                Column(Modifier.weight(1f).padding(24.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    OsCommandBar("", false, {}, {}, {})
                    OsTodayCard(today) { selected = it.index }
                    OsTiles(4, ::status) { selected = it.index }
                }
            }
        }
        shot("aurora-os-tablet")
        onAllNodesWithText("Lezioni")[0].performClick()
        assertEquals(OsModule.LEZIONI.index, selected)
    }
}
