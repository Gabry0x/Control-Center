import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Lightbulb
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.PowerSettingsNew
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.test.*
import androidx.compose.ui.unit.dp
import com.pcc.app.data.ThemeMode
import com.pcc.app.features.home.PcCard
import com.pcc.app.features.home.PcPart
import com.pcc.app.ui.components.AppBackdrop
import com.pcc.app.ui.components.ButtonTileFace
import com.pcc.app.ui.components.PcOffBanner
import com.pcc.app.ui.components.PcOffGate
import com.pcc.app.ui.components.TintBadge
import com.pcc.app.ui.theme.PccTheme
import com.pcc.app.ui.theme.Tokens
import java.io.File
import javax.imageio.ImageIO
import kotlin.test.Test
import kotlin.test.assertEquals

/** The controls of the main PC while it is off: grey, not clickable, with the button that wakes it. */
@OptIn(ExperimentalTestApi::class)
class PcOffUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }

    @Test
    fun greyed_controls_do_not_react_and_the_banner_wakes_the_pc() = runDesktopComposeUiTest(width = 400, height = 560) {
        val off = mutableStateOf(true)
        var presses = 0
        var wakes = 0
        setContent {
            PccTheme(ThemeMode.DARK, "#8555F2", effects = false) {
                AppBackdrop()
                CompositionLocalProvider(LocalContentColor provides MaterialTheme.colorScheme.onBackground) {
                    Column(Modifier.fillMaxSize().padding(Tokens.pad), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
                        if (off.value) PcOffBanner { wakes++ }
                        PcOffGate(off.value) {
                            PcCard("PC di prova", listOf(PcPart("CPU", 12.0, 41.0, Tokens.cyan), PcPart("RAM", 48.0, color = Tokens.violet),
                                PcPart("GPU", 8.0, 38.0, Tokens.violetLight)), temperatures = true, online = !off.value)
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(Tokens.gap)) {
                            listOf(Triple("Blocca", Icons.Rounded.Lock, true), Triple("Spegni", Icons.Rounded.PowerSettingsNew, true))
                                .forEach { (name, icon, pc) ->
                                    PcOffGate(off.value && pc, Modifier.weight(1f)) {
                                        ButtonTileFace(name, null, Tokens.cyan, false, Modifier.height(96.dp), onClick = { presses++ }, onLongClick = {}) { TintBadge(icon, Tokens.cyan) }
                                    }
                                }
                        }
                        Row(horizontalArrangement = Arrangement.spacedBy(Tokens.gap)) {
                            ButtonTileFace("Luce", null, Tokens.violet, false, Modifier.weight(1f).height(96.dp), {}, {}) { TintBadge(Icons.Rounded.Lightbulb, Tokens.violet) }
                            ButtonTileFace("Ricerca", null, Tokens.violet, false, Modifier.weight(1f).height(96.dp), {}, {}) { TintBadge(Icons.Rounded.Search, Tokens.violet) }
                        }
                    }
                }
            }
        }
        waitForIdle()
        ImageIO.write(onRoot().captureToImage().toAwtImage(), "png", File(out, "pc-spento.png"))
        onNodeWithText("Accendi").performClick()
        onAllNodesWithContentDescription("PC spento")[1].performClick()
        assertEquals(1, wakes)
        assertEquals(0, presses)
        off.value = false
        waitForIdle()
        onNodeWithText("Blocca").performClick()
        assertEquals(1, presses)
    }
}
