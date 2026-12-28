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
        Box(Modifier.size(390.dp, 640.dp)) {
            AppBackdrop()
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) { content() }
        }
    }

    private val quick = listOf("#FF0000", "#FF7A00", "#FFD400", "#00FF66", "#00E5FF", "#2050FF", "#8555F2", "#FF2BD6")

    @Test
    fun appColourFromCode() = runComposeUiTest {
        var picked by mutableStateOf("#8555F2")
        setContent { Phone { Text("Colore principale", color = MaterialTheme.colorScheme.onSurface); ColorPicker(picked) { picked = it } } }
        shot("color-palette")
        onNodeWithContentDescription("Scegli un altro colore").performClick()
        onNode(hasSetTextAction()).performTextReplacement("#e0457b")
        shot("color-dialog-app")
        onNodeWithText("Usa questo colore").performClick()
        assertEquals("#E0457B", picked)
    }

    @Test
    fun lightColourFromSquare() = runComposeUiTest {
        var sent by mutableStateOf<String?>(null)
        setContent { Phone { FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) { LightSwatches(quick, sent) { sent = it } } } }
        onNodeWithContentDescription("Scegli un altro colore").performClick()
        // Middle of the top edge: full intensity, hue 180 = cyan.
        onNodeWithContentDescription("Tonalità e intensità").performTouchInput { click(topCenter.copy(y = 0f)) }
        shot("color-dialog-light")
        assertEquals(null, sent)
        onNodeWithText("Usa questo colore").performClick()
        assertEquals("#00FFFF", sent)
        shot("color-light-row")
    }

    @Test
    fun cancelChangesNothing() = runComposeUiTest {
        var picked = "#8555F2"
        setContent { Phone { ColorPicker(picked) { picked = it } } }
        onNodeWithContentDescription("Scegli un altro colore").performClick()
        onNodeWithText("Annulla").performClick()
        assertEquals("#8555F2", picked)
    }
}
