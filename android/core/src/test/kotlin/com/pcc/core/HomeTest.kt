package com.pcc.core

import kotlinx.serialization.json.put
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.Json
import com.pcc.core.model.ActionStatus
import com.pcc.core.model.ActionResult
import com.pcc.core.home.OverviewMail
import com.pcc.core.home.MailSummary
import com.pcc.core.home.BriefingCards
import com.pcc.core.home.BriefingEventCard
import com.pcc.core.home.BriefingMailCard
import com.pcc.core.home.BriefingReveal
import com.pcc.core.home.BriefingWeatherCard
import com.pcc.core.home.GraphLayout
import com.pcc.core.home.GraphNode
import com.pcc.core.home.Greeting
import com.pcc.core.home.NoteGraph
import kotlin.math.hypot
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class HomeTest {
    @Test fun `the greeting follows the time of day`() {
        assertEquals("Buongiorno", Greeting.of(7))
        assertEquals("Buon pomeriggio", Greeting.of(15))
        assertEquals("Buonasera", Greeting.of(20))
        assertEquals("Buonasera", Greeting.of(2))
    }

    private val cards = BriefingCards(
        weather = BriefingWeatherCard("Firenze", 14, "coperto"),
        events = listOf(BriefingEventCard("10:00", "Riunione progetto"), BriefingEventCard("19:30", "Palestra")),
        mails = listOf(BriefingMailCard("Mario Rossi", "Preventivo"), BriefingMailCard("Segreteria", "Iscrizione esami")),
        tasks = listOf("Bozza capitolo (Tesi), oggi"),
    )

    @Test fun `each part appears when Aurora says it`() {
        assertTrue(BriefingReveal.of(cards, "", false).nothing)

        val first = BriefingReveal.of(cards, "Buonasera! A Firenze ci sono 14 gradi.", false)
        assertTrue(first.weather)
        assertFalse(first.eventsSection || first.mailsSection || first.tasksSection)

        val second = BriefingReveal.of(cards, "Ci sono 14 gradi. Hai due appuntamenti, alle 10", false)
        assertTrue(second.eventsSection)
        assertEquals(setOf(0), second.events)

        val third = BriefingReveal.of(cards, "Alle 19:30 hai la palestra. C'è un'email di Mario Rossi", false)
        assertEquals(setOf(1), third.events)
        assertEquals(setOf(0), third.mails)

        assertEquals(setOf(0), BriefingReveal.of(cards, "Oggi devi chiudere la bozza.", false).tasks)
    }

    @Test fun `an appointment about a project does not open the tasks`() {
        assertFalse(BriefingReveal.of(cards, "Alle 10:00 hai la riunione progetto.", false).tasksSection)
    }

    @Test fun `when she stops everything is on screen`() {
        val all = BriefingReveal.of(cards, "", true)
        assertTrue(all.weather)
        assertEquals(setOf(0, 1), all.events)
        assertEquals(setOf(0, 1), all.mails)
        assertEquals(setOf(0), all.tasks)
    }

    @Test fun `the graph layout is stable, apart and keeps linked notes close`() {
        val g = NoteGraph((0..7).map { GraphNode("n$it", "Nota $it", if (it < 4) "progetti" else "personale") },
            listOf(listOf("n0", "n1"), listOf("n1", "n2"), listOf("n0", "n2"), listOf("n5", "n6"), listOf("n5", "manca")))
        val p = GraphLayout.of(g)
        assertEquals(p, GraphLayout.of(g))
        assertTrue(p.all { it.x in -1.001f..1.001f && it.y in -1.001f..1.001f })
        fun d(a: Int, b: Int) = hypot(p[a].x - p[b].x, p[a].y - p[b].y)
        for (i in 0..7) for (j in i + 1..7) assertTrue(d(i, j) > 0.05f, "$i and $j overlap")
        assertTrue(d(0, 1) < d(0, 6), "linked notes should be closer than unrelated ones")
        assertEquals(4, g.links().size)
        assertEquals(setOf("n0", "n2"), g.neighbours("n1"))
        assertEquals(4, g.only("progetti").nodes.size)
        assertEquals(3, g.only("progetti").edges.size)
    }

    @Test fun `riassumi asks only the model on the PC, about the unread or else the latest emails`() {
        val mails = listOf(OverviewMail("Mario Rossi", "Preventivo", id = "m1"), OverviewMail("Segreteria", "Esami", id = "m2", unread = false))
        val some = MailSummary.action(mails)
        assertEquals("gmail.summarize_private", some.type)
        assertEquals("1", some.parameters["max"].toString())
        assertTrue("is:unread" in some.parameters["query"].toString())
        val read = MailSummary.action(mails.map { it.copy(unread = false) })
        assertEquals("8", read.parameters["max"].toString())
        assertFalse("is:unread" in read.parameters["query"].toString())

        val ok = ActionResult(ActionStatus.SUCCEEDED, "2 email lette sul PC", buildJsonObject { put("userOnly", "• Riassunto") })
        assertEquals("• Riassunto\n\n2 email lette sul PC" to true, MailSummary.read(ok))
        assertEquals("Modello non pronto" to false, MailSummary.read(ActionResult(ActionStatus.FAILED, "Modello non pronto")))
    }

    @Test fun `an overview from an older agent has unread emails without id`() {
        val old = Json.decodeFromString(OverviewMail.serializer(), """{"from":"A","subject":"B","needsReply":true}""")
        assertTrue(old.unread && old.id.isEmpty())
    }
}
