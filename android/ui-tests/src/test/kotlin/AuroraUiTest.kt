import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.test.*
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.app.data.ThemeMode
import com.pcc.app.ui.components.AuroraHologram
import com.pcc.app.ui.components.AuroraMode
import com.pcc.app.ui.components.AuroraSpokenText
import com.pcc.app.ui.theme.PccTheme
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.jarvis.AuroraSpeech
import java.io.File
import javax.imageio.ImageIO
import kotlin.test.Test

/** Aurora's hologram in each state and the spoken text under it. Screenshots go to build/shots. */
@OptIn(ExperimentalTestApi::class)
class AuroraUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }

    private fun ComposeUiTest.shot(name: String) {
        val roots = onAllNodes(isRoot())
        ImageIO.write(roots[roots.fetchSemanticsNodes().size - 1].captureToImage().toAwtImage(), "png", File(out, "$name.png"))
    }

    private val deep = Brush.verticalGradient(listOf(Color(0xFF05030B), Color(0xFF0A0614), Color(0xFF020205)))

    @Test fun `hologram states`() = runDesktopComposeUiTest(width = 1200, height = 470) {
        mainClock.autoAdvance = false
        val states = listOf(AuroraMode.STANDBY to 0f, AuroraMode.LISTENING to 0.55f, AuroraMode.THINKING to 0f, AuroraMode.SPEAKING to 0.8f)
        setContent {
            PccTheme(ThemeMode.DARK, "#8555F2", effects = false) {
                Row(Modifier.fillMaxSize().background(deep).padding(12.dp), horizontalArrangement = Arrangement.SpaceEvenly) {
                    states.forEach { (mode, lvl) ->
                        Column(horizontalAlignment = Alignment.CenterHorizontally) {
                            AuroraHologram(mode, { lvl }, Modifier.size(270.dp))
                            Text(mode.name, color = Tokens.violetLight, fontSize = 14.sp, modifier = Modifier.padding(top = 8.dp))
                        }
                    }
                }
            }
        }
        mainClock.advanceTimeBy(1600)
        shot("30-aurora-states")
    }

    @Test fun `speaking screen with the words as they are pronounced`() = runDesktopComposeUiTest(width = 420, height = 820) {
        mainClock.autoAdvance = false
        val text = "Ho acceso la luce della scrivania e ho aperto Chrome con i migliori oscilloscopi USB. Vuoi che apra il primo risultato?"
        val at = text.indexOf("oscilloscopi")
        setContent {
            PccTheme(ThemeMode.DARK, "#8555F2", effects = false) {
                Column(Modifier.fillMaxSize().background(deep).padding(16.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                    Text("AURORA", color = Tokens.violetLight, fontSize = 20.sp, modifier = Modifier.fillMaxWidth())
                    AuroraHologram(AuroraMode.SPEAKING, { 0.7f }, Modifier.size(380.dp))
                    Text("STO PARLANDO", style = MaterialTheme.typography.labelMedium, color = Tokens.violetLight)
                    Box(Modifier.height(16.dp))
                    AuroraSpokenText(AuroraSpeech(1, text).at(at, at + "oscilloscopi".length), Modifier.fillMaxWidth().height(220.dp))
                }
            }
        }
        mainClock.advanceTimeBy(1600)
        shot("31-aurora-speaking")
    }
}
