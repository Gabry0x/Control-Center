import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.*
import androidx.compose.ui.unit.dp
import com.pcc.app.data.ThemeMode
import com.pcc.app.ui.components.AppBackdrop
import com.pcc.app.ui.components.ColorPicker
import com.pcc.app.ui.components.LightSwatches
import com.pcc.app.ui.theme.PccTheme
import java.io.File
import javax.imageio.ImageIO
import kotlin.test.Test
import kotlin.test.assertEquals

/** Free colour choice, for app colours and for lights. Screenshots go to build/shots. */
@OptIn(ExperimentalTestApi::class, ExperimentalLayoutApi::class)
class ColorPickerUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }

    private fun ComposeUiTest.shot(name: String) {
        waitForIdle()
        val roots = onAllNodes(isRoot())
        ImageIO.write(roots[roots.fetchSemanticsNodes().size - 1].captureToImage().toAwtImage(), "png", File(out, "$name.png"))
    }

    @Composable
    private fun Phone(content: @Composable () -> Unit) = PccTheme(ThemeMode.DARK, "#8555F2", effects = false) {
        Box(Modifier.size(390.dp, 760.dp)) {
            AppBackdrop()
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) { content() }
        }
    }

    private val quick = listOf("#FF0000", "#FF7A00", "#FFD400", "#00FF66", "#00E5FF", "#2050FF", "#8555F2", "#FF2BD6")

    private fun ComposeUiTest.open() {
        onNodeWithContentDescription("Scegli un altro colore").performClick()
        waitForIdle()
    }

    @Test
    fun appColourFromPresetAndSlider() = runComposeUiTest {
        var picked by mutableStateOf("#8555F2")
        setContent { Phone { Text("Colore principale", color = MaterialTheme.colorScheme.onSurface); ColorPicker(picked) { picked = it } } }
        shot("color-palette")
        open()
        onNodeWithContentDescription("Rosso").performClick()
        onNodeWithContentDescription("Luminosità del colore").performSemanticsAction(SemanticsActions.SetProgress) { it(0.6f) }
        shot("color-sheet-app")
        assertEquals("#8555F2", picked)
        onNodeWithText("Usa questo colore").performScrollTo().performClick()
        assertEquals("#990000", picked)
    }

    @Test
    fun lightColourFromWheel() = runComposeUiTest {
        var sent by mutableStateOf<Pair<String, Int?>?>(null)
        setContent { Phone { FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            LightSwatches("Luce salotto", quick, sent?.first, 80) { hex, level -> sent = hex to level }
        } } }
        open()
        // Left edge of the wheel: hue 180 at full intensity.
        onNodeWithContentDescription("Ruota dei colori").performTouchInput { click(centerLeft.copy(x = 0f)) }
        shot("color-sheet-light")
        assertEquals(null, sent)
        onNodeWithText("Usa questo colore").performScrollTo().performClick()
        assertEquals("#00FFFF" to null, sent)
    }

    @Test
    fun lightBrightnessOnlyWhenMoved() = runComposeUiTest {
        var sent: Pair<String, Int?>? = null
        setContent { Phone { FlowRow { LightSwatches("Luce", quick, "#FF0000", 80) { hex, level -> sent = hex to level } } } }
        open()
        onNodeWithContentDescription("Luminosità del colore").performSemanticsAction(SemanticsActions.SetProgress) { it(0.4f) }
        onNodeWithText("Usa questo colore").performScrollTo().performClick()
        assertEquals("#FF0000" to 40, sent)
    }

    @Test
    fun cancelChangesNothing() = runComposeUiTest {
        var picked = "#8555F2"
        setContent { Phone { ColorPicker(picked) { picked = it } } }
        open()
        onNodeWithContentDescription("Ruota dei colori").performTouchInput { click(centerRight) }
        onNodeWithText("Annulla").performScrollTo().performClick()
        assertEquals("#8555F2", picked)
    }
}
