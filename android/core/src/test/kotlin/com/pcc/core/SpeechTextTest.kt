package com.pcc.core

import com.pcc.core.jarvis.SpeechText
import kotlin.test.Test
import kotlin.test.assertEquals

class SpeechTextTest {
    private fun say(s: String) = SpeechText.prepare(s).text

    @Test fun `times degrees and percentages are said in words`() {
        assertEquals("Alle 18 e 30 ci sono 12 gradi e il 30 per cento di pioggia.", say("Alle 18:30 ci sono 12°C e il 30% di pioggia."))
        assertEquals("Domani alle 9 meno 3 gradi stanotte.", say("Domani alle 9:00 -3° stanotte."))
        assertEquals("Temperatura 21,5 gradi, umidità 80 per cento.", say("Temperatura 21,5 °C, umidità 80 %."))
    }

    @Test fun `time ranges and number ranges`() {
        assertEquals("dalle 10 alle 11 e 30 Riunione", say("10:00-11:30 Riunione"))
        assertEquals("dalle 9 alle 10", say("dalle 9:00-10:00"))
        assertEquals("tra 5 e 10 minuti, da 2 a 3 giorni", say("tra 5-10 minuti, 2-3 giorni"))
    }

    @Test fun `money and units`() {
        assertEquals("Costa 12 euro e 50, cioè 12 euro e 50 o 3 euro.", say("Costa € 12,50, cioè 12,50€ o 3 EUR."))
        assertEquals("Vento a 20 chilometri orari, file da 16 gigabyte in 2 ore.", say("Vento a 20 km/h, file da 16GB in 2h."))
    }

    @Test fun `dates links abbreviations and acronyms`() {
        assertEquals("Il 17 dicembre o il primo dicembre 2026, vedi github.com eccetera.", say("Il 17/12 o il 2026-12-01, vedi https://www.github.com/Gabry0x ecc."))
        assertEquals("Il pi ci ha la gi pi u okay; per esempio apri il pi di effe numero 5.", say("Il PC ha la GPU OK; es. apri il PDF n. 5."))
        assertEquals("Leggi la guida", say("[Leggi la guida](https://example.com/guida)"))
    }

    @Test fun `markdown emoji and arrows are not read`() {
        assertEquals("Oggi hai 2 appuntamenti, poi pranzo.", say("**Oggi** hai 2 appuntamenti → poi pranzo 🍝."))
        assertEquals("Primo punto. Secondo punto", say("- Primo punto\n- Secondo punto"))
        assertEquals("Usa edge-tts e o il file nome file.txt", say("Usa `edge-tts` e/o il file nome_file.txt"))
        assertEquals("", say("😀👍"))
    }

    @Test fun `version numbers and plain text stay as they are`() {
        assertEquals("versione 2.10.3 e pi greco 3,14", say("versione 2.10.3 e pi greco 3,14"))
        assertEquals("Ciao Gabry, tutto bene?", say("Ciao Gabry, tutto bene?"))
    }

    @Test fun `spoken words map back to the written text`() {
        val written = "Alle 18:30 ok"
        val t = SpeechText.prepare(written)
        val start = t.text.indexOf("18")
        val (a, b) = t.source(start, t.text.indexOf("30") + 2)
        assertEquals("18:30", written.substring(a, b))
        val ok = t.text.indexOf("ok")
        assertEquals("ok", written.substring(t.source(ok, ok + 2).first, t.source(ok, ok + 2).second))
    }
}
