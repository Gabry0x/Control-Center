import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.graphics.toComposeImageBitmap
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.test.*
import androidx.compose.ui.unit.Density
import com.pcc.app.data.ThemeMode
import com.pcc.app.features.jarvis.BrowserProgressScreen
import com.pcc.app.features.jarvis.BrowserQuestionScreen
import com.pcc.app.ui.theme.PccTheme
import com.pcc.core.jarvis.BrowserProgress
import com.pcc.core.jarvis.JarvisConfirmation
import java.awt.Color
import java.awt.image.BufferedImage
import java.io.File
import javax.imageio.ImageIO
import kotlin.test.Test
import kotlin.test.assertTrue

/** Aurora's browser screens on phone and tablet, both ways, with made-up data: nothing overlaps, buttons stay on screen. */
@OptIn(ExperimentalTestApi::class)
class BrowserUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }
    private val sizes = listOf("tel-verticale" to (390 to 844), "tel-orizzontale" to (844 to 390), "tab-verticale" to (800 to 1280), "tab-orizzontale" to (1280 to 800))

    /** A stand-in for the picture of the page sent by the PC (a desktop window). */
    private val page: ImageBitmap = BufferedImage(1280, 800, BufferedImage.TYPE_INT_RGB).also { image ->
        image.createGraphics().run {
            color = Color(0xEEF0F5); fillRect(0, 0, 1280, 800)
            color = Color.WHITE; (0..2).forEach { fillRect(80, 160 + it * 150, 700, 90) }
            color = Color(0x0F1020); font = font.deriveFont(48f); drawString("Contattaci (pagina di prova)", 80, 100)
            color = Color(0x1D4ED8); fillRect(80, 640, 220, 90); dispose()
        }
    }.toComposeImageBitmap()

    private val fields = listOf("Nome" to "Mario Rossi", "Email" to "mario@example.com", "Messaggio" to "È libero un tavolo per 4 sabato alle 20?")
    private val question = JarvisConfirmation("q", "Lo invio?", "Sto per premere «Invia» su esempio.it. Confermi?", "sensitive",
        voice = true, site = "esempio.it", fields = fields, yes = "Invia", no = "Ferma")
    private val longQuestion = question.copy(site = "prenotazioni.ristorante-con-un-nome-lunghissimo.esempio.it",
        fields = (1..8).map { "Campo $it" to "Un testo molto lungo senzaspaziabcdefghijklmnopqrstuvwxyz0123456789 ripetuto ".repeat(2) })
    private val running = BrowserProgress("esempio.it", listOf("Ha aperto esempio.it", "Ha premuto «Contatti»"), "Sta leggendo la pagina", 3, 15, true, false, false, null, null)

    private val screens: List<Triple<String, List<String>, @Composable () -> Unit>> = listOf(
        Triple("naviga", listOf("Ferma"), { BrowserProgressScreen(running, page, {}, {}) }),
        Triple("conferma", listOf("Ferma", "Invia"), { BrowserQuestionScreen(question, page, true, {}, {}) }),
        Triple("conferma-lunga", listOf("Ferma", "Invia"), { BrowserQuestionScreen(longQuestion, page, true, {}, {}) }),
        Triple("aiuto", listOf("Ferma", "Fatto"), {
            BrowserQuestionScreen(question.copy(title = "Serve il tuo aiuto", fields = emptyList(), yes = "Fatto", done = true), null, true, {}, {})
        }),
        Triple("fine", listOf("Chiudi"), {
            BrowserProgressScreen(running.copy(running = false, done = true, open = true,
                answer = "Ho inviato la richiesta: tavolo per 4, sabato alle 20. Il sito dice che risponde via email."), null, {}, {})
        }),
    )

    @Test fun `every screen keeps its buttons whole on phone and tablet, both ways`() = check(fontScale = 1f, suffix = "")
    @Test fun `also with very large text`() = check(fontScale = 1.6f, suffix = "-testo-grande")

    private fun check(fontScale: Float, suffix: String) {
        for ((size, wh) in sizes) for ((name, buttons, screen) in screens) runDesktopComposeUiTest(wh.first, wh.second) {
            setContent {
                CompositionLocalProvider(LocalDensity provides Density(1f, fontScale)) {
                    // No text colour set here: as inside the app's dialog, the screens bring their own.
                    PccTheme(ThemeMode.DARK, "#8555F2", effects = false, content = screen)
                }
            }
            val bounds = buttons.map { onNode(hasText(it) and hasClickAction()).assertIsDisplayed().fetchSemanticsNode() }
            bounds.forEach { node ->
                val b = node.boundsInRoot
                // boundsInRoot is already clipped: a cut button is lower than its real size.
                val whole = b.height >= node.size.height && b.width >= node.size.width && node.size.height >= 48
                assertTrue(whole && b.left >= 0 && b.top >= 0 && b.right <= wh.first && b.bottom <= wh.second, "$name $size$suffix: pulsante tagliato $b ${node.size}")
            }
            if (bounds.size == 2) assertTrue(!bounds[0].boundsInRoot.overlaps(bounds[1].boundsInRoot), "$name $size$suffix: pulsanti sovrapposti")
            ImageIO.write(onRoot().captureToImage().toAwtImage(), "png", File(out, "browser-$name-$size$suffix.png"))
        }
    }
}
