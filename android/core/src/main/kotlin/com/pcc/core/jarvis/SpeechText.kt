package com.pcc.core.jarvis

import java.util.regex.Matcher
import java.util.regex.Pattern

/**
 * A text as Aurora says it ([text]) and, for each of its characters, where it comes from in the written answer, so
 * the word being spoken can still be highlighted in the text on screen (which keeps "18:30", "12 €", "5°").
 */
class SpokenText internal constructor(val text: String, private val from: IntArray, private val to: IntArray) {
    /** The written range for the spoken range [start]..[end] (end exclusive), as the voice reports words. */
    fun source(start: Int, end: Int): Pair<Int, Int> {
        if (text.isEmpty()) return 0 to 0
        val s = start.coerceIn(0, text.length - 1)
        val e = (end - 1).coerceIn(s, text.length - 1)
        return from[s] to maxOf(from[s], to[e])
    }
}

/**
 * The written answer turned into what the voice should say, for any voice (the phone's or the neural one read by the
 * PC): no markdown, links, emoji or symbols read aloud ("asterisco", "freccia destra", "km barra h"), and times,
 * dates, euro, degrees, percentages, units, abbreviations and acronyms said as an Italian would say them.
 * The text on screen does not change: [SpokenText.source] maps the spoken words back to it.
 */
object SpeechText {
    private val MONTHS = listOf("gennaio", "febbraio", "marzo", "aprile", "maggio", "giugno", "luglio", "agosto", "settembre", "ottobre", "novembre", "dicembre")

    private val UNITS = mapOf(
        "km/h" to "chilometri orari", "km" to "chilometri", "kg" to "chili", "kWh" to "chilowattora", "kW" to "chilowatt",
        "W" to "watt", "V" to "volt", "TB" to "terabyte", "GB" to "gigabyte", "MB" to "megabyte", "KB" to "kilobyte",
        "GHz" to "gigahertz", "MHz" to "megahertz", "Hz" to "hertz", "mm" to "millimetri", "cm" to "centimetri", "m" to "metri",
        "ms" to "millisecondi", "min" to "minuti", "sec" to "secondi", "h" to "ore", "fps" to "fotogrammi al secondo",
        "Mbps" to "megabit al secondo", "mAh" to "milliampereora", "l" to "litri", "ml" to "millilitri", "g" to "grammi",
    )

    /** Acronyms the voices read as a word or get wrong, spelled the Italian way. */
    private val ACRONYMS = mapOf(
        "PC" to "pi ci", "CPU" to "ci pi u", "GPU" to "gi pi u", "USB" to "u esse bi", "SSD" to "esse esse di", "HDD" to "acca di di",
        "HDMI" to "acca di emme i", "TV" to "tivù", "PDF" to "pi di effe", "SMS" to "esse emme esse", "API" to "a pi i",
        "URL" to "u erre elle", "IP" to "i pi", "VPN" to "vu pi enne", "GPS" to "gi pi esse", "AI" to "a i", "IA" to "i a",
        "OK" to "okay", "Ok" to "okay", "WiFi" to "uai fai", "Wi-Fi" to "uai fai", "wifi" to "uai fai", "DNS" to "di enne esse",
        "CEO" to "ci i o", "FAQ" to "faq", "UI" to "u i", "BT" to "bluetooth", "RGB" to "erre gi bi", "LCD" to "elle ci di",
        "NAS" to "nas", "QR" to "cu erre", "SIM" to "sim", "IVA" to "iva",
    )

    private val ABBREVIATIONS = mapOf(
        "ecc." to "eccetera", "etc." to "eccetera", "es." to "per esempio", "Es." to "Per esempio", "pag." to "pagina", "tel." to "telefono",
        "sig." to "signor", "Sig." to "Signor", "sig.ra" to "signora", "Sig.ra" to "Signora", "dott." to "dottor", "Dott." to "Dottor",
        "ca." to "circa", "max" to "massimo", "min." to "minimo", "nr." to "numero", "n." to "numero", "N." to "numero",
        "vs" to "contro", "vs." to "contro", "c.a." to "corrente anno",
    )

    private class Rule(regex: String, val say: (Matcher, String, Int) -> String?) {
        val pattern: Pattern = Pattern.compile(regex)
    }

    private const val NUM = """\d+(?:[.,]\d+)?"""
    private const val TIME = """(?:[01]?\d|2[0-3]):[0-5]\d"""

    private val rules: List<Rule> = listOf(
        // [testo](link) → testo; a bare link → its site ("github.com"), never the whole address.
        Rule("""\[([^\]\n]{1,120})]\((?:https?://|www\.)[^)\s]+\)""") { m, _, _ -> m.group(1) },
        Rule("""(?:https?://|www\.)([^\s/)\]>,;]+)[^\s)\]>]*""") { m, _, _ -> m.group(1).removePrefix("www.").trimEnd('.', ':') },
        // 2026-12-17 → 17 dicembre 2026
        Rule("""(?<!\d)(\d{4})-(\d{2})-(\d{2})(?!\d)""") { m, _, _ -> date(m.group(3), m.group(2), m.group(1)) },
        // 10:00-11:30 → dalle 10 alle 11 e 30
        Rule("""(?<![\d:])($TIME)\s*[-–]\s*($TIME)(?![\d:])""") { m, src, at ->
            val (a, b) = time(m.group(1)) to time(m.group(2))
            if (Regex("""\b(?:dalle|da)\s*$""", RegexOption.IGNORE_CASE).containsMatchIn(src.substring(maxOf(0, at - 8), at))) "$a alle $b" else "dalle $a alle $b"
        },
        // 18:30 → 18 e 30, 9:00 → 9
        Rule("""(?<![\d:])($TIME)(?![\d:])""") { m, _, _ -> time(m.group(1)) },
        // 17/12 → 17 dicembre (only a real day and month)
        Rule("""(?<![\d/])(\d{1,2})/(\d{1,2})(?:/(\d{4}|\d{2}))?(?![\d/])""") { m, _, _ -> date(m.group(1), m.group(2), m.group(3)) },
        // -3°C, 12 °, 21,5° → meno 3 gradi …
        Rule("""(?<![\w])([-−])?($NUM)\s?°(?:\s?([CF])(?![a-zA-Z]))?""") { m, _, _ ->
            (if (m.group(1) != null) "meno " else "") + m.group(2) + " gradi" + (if (m.group(3) == "F") " Fahrenheit" else "")
        },
        Rule("""°(?:\s?[CF](?![a-zA-Z]))?""") { _, _, _ -> " gradi" },
        // € 12,50 / 12,50 € / 12.50€ / 3 EUR → 12 euro e 50
        Rule("""[€$£]\s*(\d[\d.']*)(?:,(\d{1,2}))?(?!\d)""") { m, src, at -> money(m.group(1), m.group(2), currency(src[at])) },
        Rule("""(\d[\d.']*)(?:,(\d{1,2}))?\s*(€|EUR\b|\$|USD\b|£)""") { m, _, _ -> money(m.group(1), m.group(2), currency(m.group(3)[0])) },
        Rule("""[€]""") { _, _, _ -> " euro " },
        // 30% → 30 per cento
        Rule("""($NUM)\s*%""") { m, _, _ -> m.group(1) + " per cento" },
        Rule("""%""") { _, _, _ -> " per cento" },
        // 5-10 → da 5 a 10 (short numbers only: not phone numbers or codes)
        Rule("""(?<![\w.,:/-])(\d{1,4})\s*[-–]\s*(\d{1,4})(?![\w.,:/-]|,\d)""") { m, src, at ->
            val before = src.substring(maxOf(0, at - 6), at)
            when {
                Regex("""\b(?:tra|fra)\s*$""", RegexOption.IGNORE_CASE).containsMatchIn(before) -> "${m.group(1)} e ${m.group(2)}"
                Regex("""\b(?:da|dai|dal|dalle)\s*$""", RegexOption.IGNORE_CASE).containsMatchIn(before) -> "${m.group(1)} a ${m.group(2)}"
                else -> "da ${m.group(1)} a ${m.group(2)}"
            }
        },
        // 50 km/h, 2h, 16GB, 3 min → 50 chilometri orari …
        Rule("""($NUM)\s?(km/h|kWh|kW|Mbps|mAh|GHz|MHz|Hz|TB|GB|MB|KB|km|kg|mm|cm|ms|min|sec|fps|ml|W|V|h|m|l|g)(?![\p{L}\d/])""") { m, _, _ ->
            m.group(1) + " " + UNITS.getValue(m.group(2))
        },
        Rule("""(?<![\p{L}])km/h(?![\p{L}])""") { _, _, _ -> "chilometri orari" },
        // #3 → numero 3; ~20 → circa 20
        Rule("""#(\d+)""") { m, _, _ -> "numero " + m.group(1) },
        Rule("""~\s*(\d)""") { m, _, _ -> "circa " + m.group(1) },
        // ecc., es., n. 5, Sig.ra …
        Rule("""(?<![\p{L}.])(sig\.ra|Sig\.ra|c\.a\.|ecc\.|etc\.|es\.|Es\.|pag\.|tel\.|sig\.|Sig\.|dott\.|Dott\.|ca\.|min\.|nr\.|vs\.?)(?![\p{L}])""") { m, src, _ ->
            // "ecc." at the end of the text or of a line also ended the sentence
            ABBREVIATIONS[m.group(1)]?.let { if (m.group(1).endsWith(".") && (m.end() == src.length || src[m.end()] == '\n')) "$it." else it }
        },
        Rule("""(?<![\p{L}.])(n\.|N\.)\s?(?=\d)""") { _, _, _ -> "numero " },
        // PC, CPU, Wi-Fi … spelled; e/o
        Rule("""(?<![\p{L}\d-])(Wi-Fi|WiFi|wifi|[A-Z]{2,4}|Ok)(?![\p{L}\d-])""") { m, _, _ -> ACRONYMS[m.group(1)] },
        Rule("""(?<![\p{L}])e/o(?![\p{L}])""") { _, _, _ -> "e o" },
        // arrows, bullets and separators: a pause, not "freccia"
        Rule("""\s*(?:->|=>|→|⇒|➜|➔|←|⟶|•|·|▪|►|▶|\|)\s*""") { _, src, at -> if (at == 0 || src.substring(0, at).isBlank()) "" else ", " },
        Rule("""(?<=\p{L})/(?=\p{L})""") { _, _, _ -> " o " },
        Rule("""\s+&\s+|&""") { _, _, _ -> " e " },
        Rule("""(?<=[\d\s])\+(?=\s*\d)""") { _, _, _ -> " più " },
        Rule("""\s=\s""") { _, _, _ -> " uguale " },
        // markdown: headings, quotes and list markers at the start of a line, bold/italic/code marks anywhere
        Rule("""(?m)^[ \t]*(?:#{1,6}|>|[-*+])[ \t]+""") { _, _, _ -> "" },
        Rule("""\*{1,3}|_{2,3}|`{1,3}|~~""") { _, _, _ -> "" },
        Rule("""(?<=\p{L})_(?=\p{L})""") { _, _, _ -> " " },
    )

    private fun currency(c: Char) = when (c) { '$', 'U' -> "dollari"; '£' -> "sterline"; else -> "euro" }

    private fun money(units: String, cents: String?, name: String): String {
        val whole = units.trimEnd('.', '\'')
        val c = cents?.let { if (it.length == 1) it + "0" else it }?.toIntOrNull()
        return "$whole $name" + (if (c != null && c > 0) " e $c" else "")
    }

    private fun time(t: String): String {
        val (h, m) = t.split(':').map { it.toInt() }
        return if (m == 0) "$h" else "$h e $m"
    }

    private fun date(day: String, month: String, year: String?): String? {
        val d = day.toInt(); val mo = month.toInt()
        if (d !in 1..31 || mo !in 1..12) return null
        val y = year?.let { if (it.length == 2) "20$it" else it }
        return (if (d == 1) "primo" else "$d") + " " + MONTHS[mo - 1] + (y?.let { " $it" } ?: "")
    }

    /** Emoji, pictographs, variation selectors and joiners: nothing to say. */
    private fun silent(cp: Int): Boolean = cp in 0x1F000..0x1FAFF || cp in 0x2600..0x27BF || cp in 0x2B00..0x2BFF || cp in 0xFE00..0xFE0F ||
        cp == 0x200D || cp == 0x20E3 || cp in 0xE0000..0xE007F || cp in 0x1F1E6..0x1F1FF ||
        (cp >= 0x2190 && Character.getType(cp) == Character.OTHER_SYMBOL.toInt())

    fun prepare(written: String): SpokenText {
        val out = StringBuilder()
        val from = ArrayList<Int>(written.length)
        val to = ArrayList<Int>(written.length)
        val matchers = rules.map { it to it.pattern.matcher(written).useTransparentBounds(true).useAnchoringBounds(false) }

        fun emit(s: String, start: Int, end: Int) {
            for (ch in s) {
                if (ch.isWhitespace()) {
                    if (out.isEmpty() || out.last() == ' ') continue
                    out.append(' ')
                } else {
                    // "dalle 10 alle 11 ," → no space before punctuation that a rule left behind
                    if (ch in ",.;:!?" && out.endsWith(" ")) { out.setLength(out.length - 1); from.removeAt(from.lastIndex); to.removeAt(to.lastIndex) }
                    if (ch == ',' && out.endsWith(",")) continue
                    out.append(ch)
                }
                from.add(start); to.add(end)
            }
        }

        var i = 0
        while (i < written.length) {
            var matched = false
            for ((rule, m) in matchers) {
                m.region(i, written.length)
                if (!m.lookingAt() || m.end() == i) continue
                val say = rule.say(m, written, i) ?: continue
                emit(say, i, m.end())
                i = m.end()
                matched = true
                break
            }
            if (matched) continue
            val cp = written.codePointAt(i)
            val len = Character.charCount(cp)
            if (cp == '\n'.code && out.isNotEmpty() && out.trimEnd().last() !in ".,;:!?") emit(". ", i, i + 1)
            else if (!silent(cp)) emit(written.substring(i, i + len), i, i + len)
            i += len
        }
        while (out.isNotEmpty() && out.last() == ' ') { out.setLength(out.length - 1); from.removeAt(from.lastIndex); to.removeAt(to.lastIndex) }
        // A sentence that was only symbols or emoji leaves stray punctuation: nothing to say.
        if (out.none { it.isLetterOrDigit() }) return SpokenText("", IntArray(0), IntArray(0))
        return SpokenText(out.toString(), from.toIntArray(), to.toIntArray())
    }
}
