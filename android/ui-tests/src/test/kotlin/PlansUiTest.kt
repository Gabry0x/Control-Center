import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.test.ComposeUiTest
import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.captureToImage
import androidx.compose.ui.test.getBoundsInRoot
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.onRoot
import androidx.compose.ui.test.runDesktopComposeUiTest
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.dp
import com.pcc.app.features.auroraos.NextCard
import com.pcc.app.features.auroraos.PlanProposalCard
import com.pcc.app.features.auroraos.PlanSummaryCard
import com.pcc.app.features.auroraos.PlansColumns
import com.pcc.app.features.auroraos.SessionCard
import com.pcc.app.features.auroraos.WorkButton
import com.pcc.app.ui.components.AppBackdrop
import com.pcc.app.ui.theme.PccTheme
import com.pcc.app.data.ThemeMode
import com.pcc.core.commands.PlanAppInfo
import com.pcc.core.commands.PlanFocus
import com.pcc.core.commands.PlanMaterialInfo
import com.pcc.core.commands.PlanProposal
import com.pcc.core.commands.PlanRow
import com.pcc.core.commands.PlanRunning
import com.pcc.core.commands.PlanSummary
import java.io.File
import javax.imageio.ImageIO
import kotlin.test.Test
import kotlin.test.assertTrue

/** The cards of the Progetti page on a phone, a small phone with large text and a tablet. Invented plan. */
@OptIn(ExperimentalTestApi::class)
class PlansUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }

    private val rows = listOf(
        PlanRow("a", "Lun 11", "15:00 – 16:00", "Raccogliere le fonti e gli appunti della relazione di laboratorio", true),
        PlanRow("b", "Mar 12", "17:00 – 18:30", "Scrivere l'introduzione", was = "era lun 15:00"),
    )
    private val proposal = PlanProposal(
        "p", "start", "Scrivere l'introduzione", "Preparo il PC",
        open = listOf(PlanAppInfo("word", "serve"), PlanAppInfo("Appunti di laboratorio con un nome molto lungo.pdf", "file")),
        close = listOf(PlanAppInfo("discord", "non serve")), keep = listOf(PlanAppInfo("spotify", "lo tieni sempre")),
        materials = listOf(PlanMaterialInfo("Appunti.pdf", true, "nei tuoi file"), PlanMaterialInfo("Dati della prova")),
        rows = rows, confirm = "Vai: scrivi nel calendario",
    )

    private fun ComposeUiTest.page(width: Int, height: Int, fontScale: Float) = setContent {
        PccTheme(ThemeMode.DARK, "#8555F2", effects = false) {
            val density = LocalDensity.current
            CompositionLocalProvider(LocalContentColor provides MaterialTheme.colorScheme.onBackground,
                LocalDensity provides Density(density.density, fontScale)) {
                Box(Modifier.size(width.dp, height.dp)) {
                    AppBackdrop()
                    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
                        PlansColumns(
                            main = {
                                Column {
                                    PlanProposalCard(proposal, false, null, true, {}, {}, {})
                                    SessionCard(PlanRunning("b", "Scrivere l'introduzione", 90, 3000, end = "18:30", nextBreak = "17:50"), true, false, {}, {}, {}, {}, {})
                                    SessionCard(PlanRunning("c", "Esercizi di fisica", 90, 3000, paused = true), false, false, {}, {}, {}, {}, {})
                                    WorkButton("Scrivere l'introduzione della relazione di laboratorio", false, {})
                                    NextCard(PlanFocus("b", "Scrivere l'introduzione", "Relazione di prova", "domani 17:00 – 18:30", 90), false, {}, {}, {})
                                }
                            },
                            list = { PlanSummaryCard(PlanSummary("x", null, "Relazione di prova", "consegna venerdì", 1, 2, rows)) },
                        )
                    }
                }
            }
        }
    }

    private fun check(name: String, width: Int, height: Int, fontScale: Float = 1f) = runDesktopComposeUiTest(width, height) {
        mainClock.autoAdvance = false // the countdown never stops by itself
        page(width, height, fontScale)
        mainClock.advanceTimeBy(500)
        ImageIO.write(onRoot().captureToImage().toAwtImage(), "png", File(out, "$name.png"))
        // Every button fits inside the screen's width.
        listOf("Vai: scrivi nel calendario", "Cambia", "Annulla", "Riprendo", "Facciamo questo").forEach {
            val bounds = onNodeWithText(it).getBoundsInRoot()
            assertTrue(bounds.left >= 0.dp && bounds.right <= width.dp, "$it esce dallo schermo")
        }
    }

    @Test fun phone() = check("piani-telefono", 390, 2200)
    @Test fun smallPhoneLargeText() = check("piani-telefono-piccolo", 320, 3200, 1.5f)
    @Test fun tablet() = check("piani-tablet", 800, 1800)
}
