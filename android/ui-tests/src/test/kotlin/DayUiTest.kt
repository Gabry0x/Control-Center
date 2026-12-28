import kotlin.test.assertEquals
import com.pcc.app.ui.components.auroraSky
import com.pcc.app.ui.components.NoteGraphView
import androidx.compose.ui.test.swipe
import androidx.compose.ui.test.click
import androidx.compose.ui.test.performTouchInput
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.CalendarMonth
import androidx.compose.material.icons.rounded.Cloud
import androidx.compose.material.icons.rounded.Folder
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.Mail
import androidx.compose.material.icons.rounded.MusicNote
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Composable
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.test.*
import androidx.compose.ui.unit.dp
import com.pcc.app.data.ThemeMode
import com.pcc.app.features.home.Automation
import com.pcc.app.features.home.AutomationsCard
import com.pcc.app.features.home.BriefCard
import com.pcc.app.features.home.CalendarCard
import com.pcc.app.features.home.HomeTop
import com.pcc.app.features.home.MailCard
import com.pcc.app.features.home.MailDetailDialog
import com.pcc.app.features.home.MailSummaryDialog
import com.pcc.core.home.MailDetail
import com.pcc.app.features.home.FitToCell
import com.pcc.app.features.home.NotesCard
import com.pcc.app.ui.components.LocalFillRowHeight
import com.pcc.app.features.home.PcCard
import com.pcc.app.features.home.PcPart
import com.pcc.app.ui.components.AppBackdrop
import com.pcc.app.ui.components.AuroraHologram
import com.pcc.app.ui.components.AuroraMode
import com.pcc.app.ui.components.BriefingView
import com.pcc.app.ui.components.ButtonTileFace
import com.pcc.app.ui.components.NotesView
import androidx.compose.ui.test.performClick
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.components.SectionChip
import com.pcc.app.ui.components.TintBadge
import com.pcc.app.ui.theme.PccTheme
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.home.BriefingCards
import com.pcc.core.home.BriefingEventCard
import com.pcc.core.home.BriefingMailCard
import com.pcc.core.home.BriefingReveal
import com.pcc.core.home.BriefingWeatherCard
import com.pcc.core.home.GoogleOverview
import com.pcc.core.home.GraphNode
import com.pcc.core.home.NoteGraph
import com.pcc.core.home.OverviewEvent
import com.pcc.core.home.OverviewMail
import com.pcc.core.weather.WeatherNow
import androidx.compose.ui.test.performScrollTo
import java.io.File
import java.time.LocalDate
import java.time.LocalDateTime
import javax.imageio.ImageIO
import kotlin.test.Test
import kotlin.test.assertTrue

/** The 4.5.0 screens with made-up data: Home header and day cards, notes graph, briefing, sections. */
@OptIn(ExperimentalTestApi::class)
class DayUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }

    private fun ComposeUiTest.shot(name: String) {
        // No waitForIdle: Aurora's orb draws every frame, so tests with it move the clock by hand.
        val roots = onAllNodes(isRoot())
        ImageIO.write(roots[roots.fetchSemanticsNodes().size - 1].captureToImage().toAwtImage(), "png", File(out, "$name.png"))
    }

    @Composable
    private fun Dark(content: @Composable () -> Unit) = PccTheme(ThemeMode.DARK, "#8555F2", effects = false) {
        // Same text colour as the app's Scaffold.
        CompositionLocalProvider(LocalContentColor provides MaterialTheme.colorScheme.onBackground) {
            Box(Modifier.fillMaxSize()) { AppBackdrop(); content() }
        }
    }

    private val google = GoogleOverview(true,
        events = listOf(OverviewEvent("Riunione progetto", "2026-12-22", "10:00", "Aula B3"), OverviewEvent("Palestra", "2026-12-23", "19:00")),
        mails = listOf(OverviewMail("Mario Rossi", "Preventivo per il tirocinio", true), OverviewMail("Segreteria", "Iscrizione agli esami")))
    private val graph = NoteGraph(
        listOf("Profilo" to "personale", "Esame di Fisica" to "universita", "Progetto Robot" to "progetti", "Palestra" to "routine", "Caffè" to "preferenze", "Tesi" to "universita", "Viaggio" to "personale", "Sito" to "progetti")
            .mapIndexed { i, (t, a) -> GraphNode("n$i", t, a, profile = i == 0) },
        listOf(listOf("n0", "n3"), listOf("n0", "n4"), listOf("n1", "n5"), listOf("n2", "n1"), listOf("n2", "n7"), listOf("n0", "n6"), listOf("n5", "n0")))

    @Composable
    private fun Home() {
        Column(Modifier.padding(horizontal = Tokens.pad), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
            HomeTop("Buonasera", "Aurora è pronta · DESKTOP-PC01", Tokens.ok, LocalDateTime.of(2026, 12, 22, 20, 5),
                WeatherNow(9.0, 2, false, "Firenze"), {}, {}, { orbTaps++ }) { AuroraHologram(AuroraMode.STANDBY, { 0f }, it) }
            Box(Modifier.height(300.dp)) { MailCard(google, false, 200.dp) }
            Box(Modifier.height(220.dp)) { CalendarCard(google, false, LocalDate.of(2026, 12, 22), 140.dp) }
            Box(Modifier.height(260.dp)) {
                PcCard("DESKTOP-PC01", listOf(PcPart("CPU", 23.0, 52.0), PcPart("RAM", 48.0), PcPart("GPU", 41.0, 61.0)), true)
            }
            Box(Modifier.height(240.dp)) { NotesCard(graph, false, 140) {} }
            Box(Modifier.height(230.dp)) {
                BriefCard(listOf(Icons.Rounded.Cloud to "9° poco nuvoloso", Icons.Rounded.CalendarMonth to "Riunione progetto, oggi · 10:00", Icons.Rounded.Mail to "2 email, 1 da rispondere")) {}
            }
            Box(Modifier.height(230.dp)) {
                AutomationsCard(listOf(Automation("Chiamare la segreteria", "domani alle 9", true), Automation("«buonanotte»", "Spegni il PC tra 30 s")), 3) {}
            }
        }
    }

    private var orbTaps = 0

    @Test fun `home on a phone greets by the hour and the orb opens Aurora`() = runDesktopComposeUiTest(width = 360, height = 2000) {
        mainClock.autoAdvance = false
        setContent { Dark { Home() } }
        mainClock.advanceTimeBy(1500)
        onNodeWithText("Buonasera").assertExists()
        onNodeWithText("20:05").assertExists()
        onNodeWithText("Mario Rossi").assertExists()
        // Nothing runs under the orb: the words end where it starts.
        val words = onNodeWithText("Buonasera").fetchSemanticsNode().boundsInRoot
        val orb = onNode(hasClickAction() and SemanticsMatcher("apri Aurora") { n -> n.config.getOrElseNullable(androidx.compose.ui.semantics.SemanticsActions.OnClick) { null }?.label == "Apri Aurora" })
        assertTrue(words.right <= orb.fetchSemanticsNode().boundsInRoot.left + 1f)
        orb.performClick()
        assertTrue(orbTaps == 1)
        shot("40-home-phone")
    }

    @Test fun `the mail widget scrolls through all the emails, opens one and asks for a summary`() = runDesktopComposeUiTest(width = 360, height = 420) {
        val many = GoogleOverview(true, mails = (1..12).map { OverviewMail("Mittente $it", "Oggetto di prova $it", id = "m$it", date = "10:0${it % 10}", unread = it <= 3) })
        var opened = ""
        var summaries = 0
        setContent { Dark { Box(Modifier.padding(12.dp)) { MailCard(many, false, 260.dp, { opened = it.id }, { summaries++ }) } } }
        onNodeWithText("3 nuove").assertExists()
        onNodeWithText("Mittente 1").performClick()
        onNodeWithContentDescription("Riassumi le email").performClick()
        shot("46-posta")
        onNodeWithText("Mittente 12").performScrollTo().performClick()
        assertTrue(opened == "m12" && summaries == 1)
    }

    @Test fun `an email opened from the widget and the summary made on the PC`() = runDesktopComposeUiTest(width = 360, height = 640) {
        val mail = mutableStateOf<MailDetail?>(MailDetail("Mario Rossi <mario@example.com>", subject = "Preventivo", date = "oggi 10:00", body = "Testo di prova dell'email."))
        val summary = mutableStateOf(false)
        setContent { Dark {
            if (summary.value) MailSummaryDialog("• Mario Rossi chiede un preventivo." to true) {}
            else MailDetailDialog(OverviewMail("Mario Rossi", "Preventivo", id = "m1"), mail.value, {}, {})
        } }
        onNodeWithText("Testo di prova dell'email.").assertExists()
        summary.value = true
        onNodeWithText("• Mario Rossi chiede un preventivo.").assertExists()
    }

    @Test fun `a free day shows the next ones by day and an appointment opens`() = runDesktopComposeUiTest(width = 360, height = 440) {
        val later = GoogleOverview(true, events = listOf(OverviewEvent("Lezione di prova", "2026-12-23", "10:00", "Aula B3"),
            OverviewEvent("Vacanza", "2026-12-24"), OverviewEvent("Esame di prova", "2027-01-08", "09:00")))
        var opened = ""
        setContent { Dark { Box(Modifier.padding(12.dp)) { CalendarCard(later, false, LocalDate.of(2026, 12, 22), 340.dp) { opened = it.title } } } }
        onNodeWithText("Oggi libero").assertExists()
        onNodeWithText("Domani").assertExists()
        shot("47-calendario")
        onNodeWithText("Esame di prova").performScrollTo().performClick()
        assertTrue(opened == "Esame di prova")
    }

    @Test fun `home header on a tablet`() = runDesktopComposeUiTest(width = 1280, height = 420) {
        mainClock.autoAdvance = false
        setContent { Dark { Column(Modifier.padding(horizontal = 16.dp)) {
            HomeTop("Buongiorno", "Aurora è pronta · DESKTOP-PC01", Tokens.ok, LocalDateTime.of(2026, 12, 22, 8, 5),
                WeatherNow(4.0, 0, true, "Firenze"), {}, {}, {}) { AuroraHologram(AuroraMode.STANDBY, { 0f }, it) }
            Row(Modifier.fillMaxWidth().height(230.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Box(Modifier.weight(1f)) { MailCard(google, false, 140.dp) }
                Box(Modifier.weight(1f)) { CalendarCard(google, false, LocalDate.of(2026, 12, 22), 140.dp) }
                Box(Modifier.weight(1f)) { NotesCard(graph, false, 130) {} }
                Box(Modifier.weight(1f)) { MailCard(GoogleOverview(false), false, 140.dp) }
            }
        } } }
        mainClock.advanceTimeBy(1500)
        shot("41-home-tablet")
    }

    @Test fun `on the Home graph a tap on a note opens it, elsewhere the card`() = runDesktopComposeUiTest(width = 360, height = 300) {
        var note: String? = null
        var card = 0
        val one = NoteGraph(listOf(GraphNode("sola", "Sola", "progetti")))
        setContent { Dark { Box(Modifier.height(260.dp)) { NotesCard(one, false, 160, onNote = { note = it }) { card++ } } } }
        waitForIdle()
        val drawing = onNodeWithContentDescription("Grafo delle note: 1 note", useUnmergedTree = true)
        drawing.performTouchInput { click(androidx.compose.ui.geometry.Offset(10f, 10f)) }
        assertEquals(1 to null, card to note)
        // A single note sits in the middle of the room left for the graph.
        drawing.performTouchInput { click(androidx.compose.ui.geometry.Offset(center.x, center.y - 6.dp.toPx())) }
        assertEquals(1 to "sola", card to note)
    }

    @Test fun `in its dashboard cell the note graph takes the room under the title`() = runDesktopComposeUiTest(width = 360, height = 420) {
        // As on the Home: the cell has a height, its content is measured with no maximum (FitToCell).
        setContent { Dark { Box(Modifier.height(344.dp)) { FitToCell { CompositionLocalProvider(LocalFillRowHeight provides true) { NotesCard(graph, false, 220) {} } } } } }
        // Unmerged: the merged node is the whole card, which is tall even with an empty graph.
        val drawn = onNodeWithContentDescription("Grafo delle note: ${graph.nodes.size} note", useUnmergedTree = true).getUnclippedBoundsInRoot()
        shot("47-note-cella")
        assertTrue(drawn.bottom - drawn.top > 200.dp, "graph ${drawn.bottom - drawn.top} tall")
    }

    @Test fun `on the Note tab a note is picked and can be dragged`() = runDesktopComposeUiTest(width = 360, height = 640) {
        val picked = mutableListOf<String?>()
        val one = NoteGraph(listOf(GraphNode("sola", "Sola", "progetti")))
        setContent { Dark { NoteGraphView(one, Modifier.fillMaxSize(), onSelect = { picked += it }) } }
        waitForIdle()
        val drawing = onNodeWithContentDescription("Grafo delle note: 1 note")
        drawing.performTouchInput { swipe(androidx.compose.ui.geometry.Offset(center.x, center.y - 6.dp.toPx()), androidx.compose.ui.geometry.Offset(60f, 100f)) }
        waitForIdle()
        assertTrue(picked.isEmpty(), "a drag is not a tap")
    }

    @Test fun `the graph with many notes`() {
        val areas = listOf("universita", "progetti", "personale", "preferenze", "routine", "conversazioni", "generale")
        val names = listOf("Analisi 2", "Tesi", "Reti", "Esami", "Robot", "Domotica", "Bot musica", "Dentista", "Ricette", "Piante",
            "Stile risposte", "Caffè", "Musica", "Weekend", "Sera", "Studio", "Lunedì", "Martedì", "Venerdì", "Auto", "Regali", "Palestra",
            "Libri", "Sito", "Server", "Appunti Java", "Orario", "Mattina", "Cucina", "Film")
        val nodes = listOf(GraphNode("p", "profilo", "generale", true)) + names.mapIndexed { i, t -> GraphNode("n$i", t, areas[(i / 4) % 7]) }
        val edges = names.indices.flatMap { i ->
            listOfNotNull(if (i % 4 != 3 && i + 1 < names.size) listOf("n$i", "n${i + 1}") else null,
                if (i % 4 == 0) listOf("p", "n$i") else null, if (i % 5 == 1 && i + 9 < names.size) listOf("n$i", "n${i + 9}") else null)
        }
        val many = NoteGraph(nodes, edges)
        for ((size, name) in listOf((360 to 620) to "47-grafo-telefono", (1100 to 700) to "48-grafo-tablet")) {
            runDesktopComposeUiTest(width = size.first, height = size.second) {
                setContent { Dark { NoteGraphView(many, Modifier.fillMaxSize().auroraSky(), onSelect = {}) } }
                waitForIdle()
                shot(name)
            }
        }
        runDesktopComposeUiTest(width = 360, height = 320) {
            setContent { Dark { Box(Modifier.padding(12.dp).height(290.dp)) { NotesCard(many, false, 200) {} } } }
            waitForIdle()
            shot("49-grafo-home")
        }
    }

    private fun notes(width: Int, height: Int, name: String) = runDesktopComposeUiTest(width = width, height = height) {
        val selected = mutableStateOf<String?>(null)
        setContent { Dark { NotesView(graph, null, selected.value, "Ripassare i circuiti prima di venerdì.", { selected.value = it }, {}) } }
        waitForIdle()
        onNodeWithText("8 note · tocca un nodo").assertExists()
        selected.value = "n1"
        waitForIdle()
        onNodeWithText("Collegata a").assertExists()
        onNodeWithText("Ripassare i circuiti prima di venerdì.").assertExists()
        shot(name)
    }

    @Test fun `notes graph on a phone`() = notes(360, 740, "42-note-phone")
    @Test fun `notes graph on a tablet`() = notes(1100, 700, "43-note-tablet")

    @Test fun `notes tab also lists what Aurora remembers`() = runDesktopComposeUiTest(width = 360, height = 740) {
        setContent { Dark { NotesView(graph, null, null, null, {}, {}) {
            listOf(Triple("Preferenze operative", "Preferenze", "- browser: Chrome\n- risposte: brevi"),
                Triple("Palestra", "Routine · imparata da Aurora", "Va in palestra il lunedì e il giovedì alle 19."),
                Triple("Esame di Analisi", "Università · fino al 15 febbraio", "Appello a metà febbraio, ripassare gli integrali.")).forEach { (title, meta, text) ->
                PccCard(Modifier.fillMaxWidth()) {
                    androidx.compose.material3.Text(title, style = MaterialTheme.typography.bodyLarge)
                    androidx.compose.material3.Text(meta, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    androidx.compose.material3.Text(text, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        } } }
        onNodeWithText("Elenco").performClick()
        waitForIdle()
        onNodeWithText("Preferenze operative").assertExists()
        shot("50-note-elenco")
        onNodeWithText("Grafo").performClick()
        waitForIdle()
        onNodeWithText("8 note · tocca un nodo").assertExists()
    }

    private val cards = BriefingCards("today", BriefingWeatherCard("Firenze", 9, "poco nuvoloso", 2, 4, 12, 20),
        listOf(BriefingEventCard("10:00", "Riunione progetto", "Aula B3"), BriefingEventCard("19:00", "Palestra")),
        listOf(BriefingMailCard("Mario Rossi", "Preventivo", true)), listOf("Bozza capitolo (Tesi), oggi"))

    private fun briefing(width: Int, height: Int, spoken: String, name: String, check: ComposeUiTest.() -> Unit) = runDesktopComposeUiTest(width = width, height = height) {
        mainClock.autoAdvance = false
        setContent { Dark {
            BriefingView(cards, BriefingReveal.of(cards, spoken, false), true, {}, {}, orb = { AuroraHologram(AuroraMode.SPEAKING, { 0.3f }, it) }) {
                androidx.compose.material3.Text(spoken)
            }
        } }
        // Rows are composed during layout: draw while the clock moves, so they can come in.
        repeat(20) { mainClock.advanceTimeBy(100); onAllNodes(isRoot())[0].captureToImage() }
        check()
        shot(name)
    }

    @Test fun `the briefing shows only what Aurora has said`() = briefing(360, 740, "Fuori ci sono 9 gradi. Alle 10:00 hai la riunione.", "44-briefing-phone") {
        onNodeWithText("Riunione progetto").assertExists()
        onNodeWithText("Palestra").assertDoesNotExist()
        onNodeWithText("Email da leggere").assertDoesNotExist()
    }

    @Test fun `the briefing on a tablet`() = briefing(1100, 700, "Ci sono 9 gradi, hai la riunione, la palestra, un'email di Mario Rossi e la bozza.", "45-briefing-tablet") {
        onNodeWithText("Mario Rossi").assertExists()
    }

    @Test fun `sections chips and tiles`() = runDesktopComposeUiTest(width = 360, height = 420) {
        setContent { Dark { Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                SectionChip("Audio", Icons.Rounded.MusicNote, Tokens.cyan, 6, true, false, false) {}
                SectionChip("Sistema", Icons.Rounded.Lock, Tokens.violetLight, 4, false, false, false) {}
            }
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                ButtonTileFace("Blocca", null, Tokens.violetLight, false, Modifier.width(100.dp).height(96.dp), {}, {}) { TintBadge(Icons.Rounded.Lock, Tokens.violetLight) }
                ButtonTileFace("Documenti", "Apre la cartella", Tokens.cyan, true, Modifier.width(200.dp).height(96.dp), {}, {}) { TintBadge(Icons.Rounded.Folder, Tokens.cyan) }
            }
        } } }
        waitForIdle()
        shot("46-sezioni")
    }
}
