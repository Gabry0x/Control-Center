package com.pcc.core.commands

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.Serializable
import java.time.LocalDate
import java.time.YearMonth
import java.time.format.DateTimeFormatter
import java.time.format.TextStyle
import java.util.Locale

// ---- Wire models (shared/Protocol/api.md, "Frigo") ----------------------------------------------------------------

@Serializable
data class FridgeItemInfo(
    val id: String,
    val name: String,
    /** yyyy-MM-dd. */
    val expires: String,
    /** "scadenza" (da consumarsi entro) or "tmc" (preferibilmente entro). */
    val kind: String = FridgeKind.USE_BY.wire,
    val barcode: String? = null,
    /** Negative = already expired. */
    val daysLeft: Int = 0,
    /** "scade domani", "è scaduto ieri". */
    val `when`: String = "",
)

@Serializable
data class FridgeList(val items: List<FridgeItemInfo> = emptyList())

@Serializable
data class FridgeRequest(val name: String? = null, val expires: String? = null, val kind: String? = null, val barcode: String? = null)

@Serializable
data class ProductName(val found: Boolean = false, val barcode: String = "", val name: String? = null, val quantity: String? = null, val source: String? = null)

/** The PC's fridge list as the app reaches it. */
interface FridgeApi {
    suspend fun list(): FridgeList
    suspend fun add(item: FridgeRequest): FridgeList
    suspend fun update(id: String, item: FridgeRequest): FridgeList
    suspend fun remove(id: String): FridgeList
    suspend fun product(barcode: String): ProductName
}

enum class FridgeKind(val wire: String, val label: String) {
    USE_BY("scadenza", "Da consumarsi entro"), BEST_BEFORE("tmc", "Preferibilmente entro");

    companion object { fun of(wire: String?) = entries.firstOrNull { it.wire == wire } ?: USE_BY }
}

// ---- Reading the date printed on a package ----------------------------------------------------------------------

/** A date found in the text of a package, with what it means and how sure the reading is. */
data class ExpiryGuess(val date: LocalDate, val kind: FridgeKind, val matched: String, val score: Int) {
    /** Next to "scad…", "entro", "exp" or a complete day/month/year: good enough to stop scanning. */
    val confident: Boolean get() = score >= 3
}

/**
 * Finds the expiry date in the text that the camera read on a package (on the phone, no AI): "da consumarsi entro il
 * 12/03/2027", "TMC 03.2027", "12 MAR 27", "EXP 2027-03-12", "preferibilmente entro fine 03/27". Dates next to
 * "prod." or "lotto" are production dates and lose; with several dates the one next to an expiry word wins, then
 * the latest. Common camera mistakes in numbers (O for 0, I or l for 1) are fixed first.
 */
object ExpiryDateParser {
    private val months = mapOf(
        "GEN" to 1, "JAN" to 1, "FEB" to 2, "MAR" to 3, "APR" to 4, "MAG" to 5, "MAY" to 5, "GIU" to 6, "JUN" to 6,
        "LUG" to 7, "JUL" to 7, "AGO" to 8, "AUG" to 8, "SET" to 9, "SEP" to 9, "OTT" to 10, "OCT" to 10, "NOV" to 11, "DIC" to 12, "DEC" to 12,
    )
    private const val MON = "(GEN|JAN|FEB|MAR|APR|MAG|MAY|GIU|JUN|LUG|JUL|AGO|AUG|SET|SEP|OTT|OCT|NOV|DIC|DEC)[A-Z]*\\.?"
    private val expiryWords = Regex("SCAD|ENTRO|CONSUMARS|EXP|BEST BEFORE|USE BY|\\bBB\\b|\\bTMC\\b|\\bDLC\\b|\\bMHD\\b|VALID")
    private val bestBeforeWords = Regex("PREFERIB|\\bTMC\\b|BEST BEFORE|\\bBB\\b|\\bMHD\\b|\\bDLUO\\b|\\bDDM\\b")
    private val useByWords = Regex("DA CONSUMARSI ENTRO|CONSUMARE ENTRO|USE BY|\\bDLC\\b")
    private val productionWords = Regex("PROD|CONF\\b|CONFEZ|PACK|IMBALL|LOTTO|\\bLOT\\b|\\bL\\.|FABBR|MANUF")

    private data class Found(val date: LocalDate, val start: Int, val end: Int, val dayKnown: Boolean, val text: String)

    fun find(text: String, today: LocalDate): ExpiryGuess? = candidates(text, today).maxWithOrNull(compareBy<ExpiryGuess> { it.score }.thenBy { it.date })

    fun candidates(raw: String, today: LocalDate): List<ExpiryGuess> {
        val t = fixDigits(raw.uppercase(Locale.ROOT).replace('\n', ' ').replace(Regex("\\s+"), " "))
        val found = mutableListOf<Found>()
        fun add(m: MatchResult, date: LocalDate?, dayKnown: Boolean) {
            if (date == null) return
            if (found.any { m.range.first < it.end && it.start < m.range.last + 1 }) return // already read by a longer pattern
            found += Found(date, m.range.first, m.range.last + 1, dayKnown, m.value.trim())
        }
        // 2027-03-12
        Regex("\\b(20\\d{2})[-./](\\d{1,2})[-./](\\d{1,2})\\b").findAll(t).forEach { m ->
            add(m, date(m.groupValues[1].toInt(), m.groupValues[2].toInt(), m.groupValues[3].toInt()), true)
        }
        // 12/03/2027, 12.03.27, 12-03-27, 12 03 27 (spaces only next to an expiry word, see below)
        Regex("\\b(\\d{1,2})\\s?([./-])\\s?(\\d{1,2})\\s?\\2\\s?(\\d{4}|\\d{2})\\b").findAll(t).forEach { m ->
            add(m, date(year(m.groupValues[4]), m.groupValues[3].toInt(), m.groupValues[1].toInt()), true)
        }
        // 12 MAR 2027, 12MAR27, 12 MARZO
        Regex("\\b(\\d{1,2})\\s?$MON\\s?(\\d{4}|\\d{2})?(?![0-9])").findAll(t).forEach { m ->
            val month = months[m.groupValues[2]] ?: return@forEach
            val y = m.groupValues[3]
            val d = if (y.isEmpty()) nextOccurrence(m.groupValues[1].toInt(), month, today) else date(year(y), month, m.groupValues[1].toInt())
            add(m, d, true)
        }
        // MAR 2027, MARZO 27 → end of the month
        Regex("\\b$MON\\s?(\\d{4}|\\d{2})(?![0-9])").findAll(t).forEach { m ->
            val month = months[m.groupValues[1]] ?: return@forEach
            add(m, endOfMonth(year(m.groupValues[2]), month), false)
        }
        // 03/2027, 03.27 → end of the month (typical of "preferibilmente entro")
        Regex("\\b(\\d{1,2})\\s?[./-]\\s?(20\\d{2}|\\d{2})\\b").findAll(t).forEach { m ->
            val month = m.groupValues[1].toInt()
            val y = m.groupValues[2]
            if (month !in 1..12) return@forEach
            if (y.length == 2 && y.toInt() in 1..12 && month in 1..31) {
                // "12.03" could be day.month without a year: only next to an expiry word, as the next such day.
                if (!near(t, m.range.first, expiryWords, 30)) return@forEach
                add(m, nextOccurrence(month, y.toInt(), today), true)
                return@forEach
            }
            add(m, endOfMonth(year(y), month), false)
        }
        // "SCAD 12 03 27": numbers separated only by spaces, accepted right after an expiry word.
        Regex("\\b(\\d{1,2}) (\\d{1,2}) (\\d{4}|\\d{2})\\b").findAll(t).forEach { m ->
            if (near(t, m.range.first, expiryWords, 25)) add(m, date(year(m.groupValues[3]), m.groupValues[2].toInt(), m.groupValues[1].toInt()), true)
        }

        return found.mapNotNull { f ->
            if (f.date < today.minusDays(90) || f.date > today.plusYears(6)) return@mapNotNull null
            var score = 1
            if (near(t, f.start, expiryWords, 45)) score += 3
            if (near(t, f.start, productionWords, 18)) score -= 4
            if (f.dayKnown && f.text.count { it.isDigit() } >= 6) score += 1
            if (f.date < today) score -= 1
            val bestBefore = near(t, f.start, bestBeforeWords, 60) && !near(t, f.start, useByWords, 40)
            val kind = if (bestBefore || (!f.dayKnown && !near(t, f.start, useByWords, 40))) FridgeKind.BEST_BEFORE else FridgeKind.USE_BY
            ExpiryGuess(f.date, kind, f.text, score)
        }
    }

    /** O → 0, I/l/| → 1 inside groups that are clearly numbers ("12/O3/2O27", "l2.03.27"). */
    fun fixDigits(t: String): String = Regex("[0-9OIL|]{1,4}(?:\\s?[./-]\\s?[0-9OIL|]{1,4}){1,2}").replace(t) { m ->
        if (m.value.count { it.isDigit() } < 2) m.value else m.value.replace('O', '0').replace('I', '1').replace('L', '1').replace('|', '1')
    }

    private fun near(t: String, at: Int, words: Regex, chars: Int): Boolean =
        words.containsMatchIn(t.substring((at - chars).coerceAtLeast(0), at))

    private fun year(y: String): Int = if (y.length == 2) 2000 + y.toInt() else y.toInt()

    private fun date(y: Int, m: Int, d: Int): LocalDate? = runCatching { LocalDate.of(y, m, d) }.getOrNull()

    private fun endOfMonth(y: Int, m: Int): LocalDate? = runCatching { YearMonth.of(y, m).atEndOfMonth() }.getOrNull()

    private fun nextOccurrence(day: Int, month: Int, today: LocalDate): LocalDate? {
        val d = date(today.year, month, day) ?: return null
        return if (d < today.minusDays(30)) date(today.year + 1, month, day) else d
    }

    /**
     * The product name when there is no barcode: the line written biggest on the package (brand or product), skipping
     * lines that are mostly numbers or about the date. [lines] are the text with its height in pixels.
     */
    fun guessName(lines: List<Pair<String, Int>>): String? = lines
        .map { (s, h) -> s.trim() to h }
        .filter { (s, _) ->
            s.count { it.isLetter() } >= 3 && s.count { it.isDigit() } * 2 < s.length && s.length <= 40 &&
                !expiryWords.containsMatchIn(s.uppercase(Locale.ROOT)) && !productionWords.containsMatchIn(s.uppercase(Locale.ROOT))
        }
        .maxByOrNull { it.second }?.first
        ?.lowercase(Locale.ITALIAN)?.replaceFirstChar { it.titlecase(Locale.ITALIAN) }
}

// ---- Screen logic ---------------------------------------------------------------------------------------------

/** What the scanner still needs, shown over the camera. */
enum class ScanStep { BOTH, DATE, BARCODE_OR_NAME, REVIEW }

/** The package being scanned. Barcode and date can be read in any order; everything can be corrected before saving. */
data class ScanDraft(
    val barcode: String? = null,
    val name: String = "",
    /** Looking the barcode up on the PC. */
    val lookingUp: Boolean = false,
    /** The barcode is unknown: the user writes or says the name. */
    val unknownProduct: Boolean = false,
    val date: LocalDate? = null,
    val kind: FridgeKind = FridgeKind.USE_BY,
    /** The user moved on without a barcode (no barcode on the package). */
    val skipBarcode: Boolean = false,
    /** The user is writing the date by hand. */
    val manualDate: Boolean = false,
) {
    val step: ScanStep get() = when {
        date == null && barcode == null && !skipBarcode -> ScanStep.BOTH
        date == null -> ScanStep.DATE
        barcode == null && !skipBarcode && name.isBlank() -> ScanStep.BARCODE_OR_NAME
        else -> ScanStep.REVIEW
    }

    val hint: String get() = when (step) {
        ScanStep.BOTH -> "Inquadra il codice a barre o la data di scadenza"
        ScanStep.DATE -> if (name.isNotBlank()) "$name: ora gira la confezione e inquadra la data" else "Ora gira la confezione e inquadra la data"
        ScanStep.BARCODE_OR_NAME -> "Data trovata. Inquadra il codice a barre, o scrivi il nome"
        ScanStep.REVIEW -> "Controlla e salva"
    }
}

data class FridgeUiState(
    val items: List<FridgeItemInfo> = emptyList(),
    val scan: ScanDraft? = null,
    /** The food being changed by hand (also used for "aggiungi senza fotocamera"). */
    val edit: FridgeEdit? = null,
    val loaded: Boolean = false,
    val busy: Boolean = false,
    val error: String? = null,
    val notice: String? = null,
) {
    val expired: List<FridgeItemInfo> get() = items.filter { it.daysLeft < 0 }
    val soon: List<FridgeItemInfo> get() = items.filter { it.daysLeft in 0..2 }
    val later: List<FridgeItemInfo> get() = items.filter { it.daysLeft > 2 }
}

/** A food written or corrected by hand (null id = new). [date] is dd/MM/yyyy as typed. */
data class FridgeEdit(val id: String? = null, val name: String = "", val date: String = "", val kind: FridgeKind = FridgeKind.USE_BY)

/**
 * The Frigo section's logic. The camera hands every frame's barcodes and text to [onBarcode] and [onText]; the date
 * is accepted when the same one is read in two frames in a row (a single blurred frame can misread a digit).
 */
class FridgeController(private val api: () -> FridgeApi?, private val today: () -> LocalDate = { LocalDate.now() }) {
    private val _state = MutableStateFlow(FridgeUiState())
    val state: StateFlow<FridgeUiState> = _state.asStateFlow()
    private inline fun <T> attempt(block: () -> T): Result<T> = request({ _state.update { it.copy(busy = false) } }, block)
    private var lastDate: LocalDate? = null
    private var sameDate = 0

    fun dismissNotice() = _state.update { it.copy(notice = null, error = null) }

    suspend fun load() {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null) }
        attempt { a.list() }
            .onSuccess { l -> _state.update { it.copy(items = l.items, busy = false, loaded = true) } }
            .onFailure { e -> fail(MemoryController.explain(e)) }
    }

    // ---- scanning

    fun startScan() { lastDate = null; sameDate = 0; _state.update { it.copy(scan = ScanDraft(), error = null) } }
    fun cancelScan() = _state.update { it.copy(scan = null) }
    fun updateScan(change: (ScanDraft) -> ScanDraft) = _state.update { s -> s.copy(scan = s.scan?.let(change)) }

    /** A barcode seen by the camera: the first one is kept and its name asked to the PC. */
    suspend fun onBarcode(code: String) {
        val s = _state.value.scan ?: return
        if (s.barcode != null || !isBarcode(code)) return
        updateScan { it.copy(barcode = code, lookingUp = true) }
        val name = attempt { api()?.product(code) }.getOrNull()
        updateScan { d ->
            if (name?.found == true && !name.name.isNullOrBlank() && d.name.isBlank()) d.copy(name = name.name, lookingUp = false)
            else d.copy(lookingUp = false, unknownProduct = d.name.isBlank())
        }
    }

    /** The text the camera read in one frame ([lines] with their height, for the name when there is no barcode). */
    fun onText(text: String, lines: List<Pair<String, Int>> = emptyList()) {
        val s = _state.value.scan ?: return
        if (s.date != null || s.manualDate) return
        val guess = ExpiryDateParser.find(text, today())?.takeIf { it.confident } ?: return
        if (guess.date == lastDate) sameDate++ else { lastDate = guess.date; sameDate = 1 }
        if (sameDate < 2) return
        updateScan { d ->
            val name = if (d.name.isBlank() && d.barcode == null) ExpiryDateParser.guessName(lines).orEmpty() else d.name
            d.copy(date = guess.date, kind = guess.kind, name = name)
        }
    }

    /** Wrong date: read again (or write it by hand with [manual]). */
    fun retryDate(manual: Boolean = false) { lastDate = null; sameDate = 0; updateScan { it.copy(date = null, manualDate = manual) } }

    fun setScanDate(typed: String): Boolean {
        val d = parseTyped(typed, today()) ?: run { fail("Data non valida: scrivi per esempio 28/12/2026"); return false }
        _state.update { it.copy(error = null) }
        updateScan { it.copy(date = d, manualDate = false) }
        return true
    }

    suspend fun saveScan() {
        val d = _state.value.scan ?: return
        val date = d.date ?: return fail("Manca la data di scadenza")
        if (d.name.isBlank()) return fail("Scrivi cos'è (es. «latte»)")
        call { a ->
            val l = a.add(FridgeRequest(d.name.trim(), date.toString(), d.kind.wire, d.barcode))
            _state.update { it.copy(items = l.items, scan = null, notice = "Segnato ${d.name.trim()}, ${spoken(date, today())}") }
        }
    }

    // ---- editing by hand

    fun newItem() = _state.update { it.copy(edit = FridgeEdit()) }
    fun editItem(i: FridgeItemInfo) = _state.update {
        it.copy(edit = FridgeEdit(i.id, i.name, LocalDate.parse(i.expires).format(TYPED), FridgeKind.of(i.kind)))
    }
    fun updateEdit(change: (FridgeEdit) -> FridgeEdit) = _state.update { s -> s.copy(edit = s.edit?.let(change)) }
    fun closeEdit() = _state.update { it.copy(edit = null) }

    suspend fun saveEdit() {
        val e = _state.value.edit ?: return
        if (e.name.isBlank()) return fail("Scrivi cos'è (es. «latte»)")
        val date = parseTyped(e.date, today()) ?: return fail("Data non valida: scrivi per esempio 28/12/2026")
        call { a ->
            val req = FridgeRequest(e.name.trim(), date.toString(), e.kind.wire)
            val l = if (e.id == null) a.add(req) else a.update(e.id, req)
            _state.update { it.copy(items = l.items, edit = null) }
        }
    }

    /** "Finito": the food leaves the list. */
    suspend fun finished(i: FridgeItemInfo) = call { a ->
        val l = a.remove(i.id)
        _state.update { it.copy(items = l.items, edit = null, notice = "Tolto ${i.name}") }
    }

    private suspend fun call(work: suspend (FridgeApi) -> Unit) {
        val a = api() ?: return fail(NO_PC)
        _state.update { it.copy(busy = true, error = null) }
        attempt { work(a) }
            .onSuccess { _state.update { it.copy(busy = false) } }
            .onFailure { e -> fail(MemoryController.explain(e)) }
    }

    private fun fail(message: String) = _state.update { it.copy(busy = false, error = message) }

    companion object {
        const val NO_PC = "Collega il PC: la lista del frigo sta nella cartella della memoria sul PC"
        val TYPED: DateTimeFormatter = DateTimeFormatter.ofPattern("dd/MM/yyyy")

        fun isBarcode(code: String) = code.length in 8..14 && code.all { it.isDigit() }

        /**
         * "scansiona una confezione", "aggiungi una scadenza", "apri la fotocamera del frigo": the app opens the scanner
         * instead of asking the PC. Not "aggiungi una scadenza al progetto…" (projects) nor "ho messo il latte, scade il 28".
         */
        fun isScanRequest(text: String): Boolean {
            val n = java.text.Normalizer.normalize(text.lowercase(Locale.ITALIAN), java.text.Normalizer.Form.NFD)
                .replace(Regex("\\p{Mn}+"), "").replace(Regex("[^a-z0-9]+"), " ").trim()
            if (Regex("progett|attivit|task|calendar|appuntament|promemoria|document|contratt|bollett").containsMatchIn(n)) return false
            return Regex("\\b(?:scansion\\w*|scanneri\\w*|scannerizz\\w*|scann\\w*)\\b").containsMatchIn(n) ||
                Regex("\\b(?:aggiungi|segna|metti|inserisci|nuova)\\b.*\\bscadenz[ae]\\b(?!.*\\bscade\\b)").containsMatchIn(n) && !Regex("\\b\\d{1,2}\\b").containsMatchIn(n) ||
                Regex("\\bfotocamera\\b.*\\bfrigo|\\bfrigo\\b.*\\bfotocamera").containsMatchIn(n)
        }

        /** "28/12/2026", "28/12/26", "28/12" (next such day), "28.12.2026", "2026-12-28". */
        fun parseTyped(s: String, today: LocalDate): LocalDate? {
            val t = s.trim().trimEnd('/', '.', '-').trim()
            if (t.isEmpty()) return null
            runCatching { return LocalDate.parse(t) }
            val m = Regex("^(\\d{1,2})\\s*[./-]\\s*(\\d{1,2})(?:\\s*[./-]\\s*(\\d{2}|\\d{4}))?$").find(t) ?: return null
            val day = m.groupValues[1].toInt()
            val month = m.groupValues[2].toInt()
            val y = m.groupValues[3]
            return runCatching {
                if (y.isEmpty()) LocalDate.of(today.year, month, day).let { if (it < today.minusDays(30)) it.plusYears(1) else it }
                else LocalDate.of(if (y.length == 2) 2000 + y.toInt() else y.toInt(), month, day)
            }.getOrNull()
        }

        /**
         * The date field while it is being written: the number keyboard of many phones has no «/», so it appears by
         * itself after day and month («28122026» → «28/12/2026»). A «.», «-», «,» or space closes a part early
         * («3.1.» → «3/1/»). Only what is added at the end is touched: deleting and fixing in the middle stay as typed.
         */
        fun formatTyping(before: String, after: String): String {
            if (after.length <= before.length || !after.startsWith(before)) return after
            if (runCatching { LocalDate.parse(after) }.isSuccess) return after // a pasted 2026-12-28
            val out = StringBuilder()
            var part = 0
            var digits = 0
            for (c in after) {
                if (c.isDigit()) {
                    if (part == 2 && digits == 4) continue
                    out.append(c)
                    digits++
                    if (part < 2 && digits == 2) { out.append('/'); part++; digits = 0 }
                } else if (c in "/.-, " && part < 2 && digits > 0) {
                    out.append('/')
                    part++
                    digits = 0
                }
            }
            return out.toString()
        }

        /** "scade domani", "scade il 26 dicembre" (before saving, as the PC will say it). */
        fun spoken(date: LocalDate, today: LocalDate = LocalDate.now()): String {
            val days = java.time.temporal.ChronoUnit.DAYS.between(today, date)
            return when {
                days < 0 -> "già scaduto"
                days == 0L -> "scade oggi"
                days == 1L -> "scade domani"
                else -> "scade il ${date.dayOfMonth} ${date.month.getDisplayName(TextStyle.FULL, Locale.ITALIAN)}" + if (date.year != today.year) " ${date.year}" else ""
            }
        }
    }
}
