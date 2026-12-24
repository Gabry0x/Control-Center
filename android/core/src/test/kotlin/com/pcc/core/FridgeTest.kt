package com.pcc.core

import com.pcc.core.commands.ExpiryDateParser
import com.pcc.core.commands.FridgeApi
import com.pcc.core.commands.FridgeController
import com.pcc.core.commands.FridgeItemInfo
import com.pcc.core.commands.FridgeKind
import com.pcc.core.commands.FridgeList
import com.pcc.core.commands.FridgeRequest
import com.pcc.core.commands.ProductName
import com.pcc.core.commands.ScanStep
import kotlinx.coroutines.runBlocking
import java.time.LocalDate
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** Fridge: the expiry date read from a package's text, the scan steps in any order, saving. Invented data only. */
class FridgeTest {
    private val today = LocalDate.of(2026, 12, 21)
    private fun read(text: String) = ExpiryDateParser.find(text, today)

    @Test
    fun readsTheCommonItalianFormats() {
        assertEquals(LocalDate.of(2027, 3, 12), read("Da consumarsi entro il 12/03/2027")!!.date)
        assertEquals(LocalDate.of(2027, 1, 4), read("SCAD. 04.01.27 L2345")!!.date)
        assertEquals(LocalDate.of(2026, 12, 28), read("da consumarsi entro: 28-12-26")!!.date)
        assertEquals(LocalDate.of(2027, 3, 12), read("EXP 2027-03-12")!!.date)
        assertEquals(LocalDate.of(2027, 3, 12), read("12 MAR 2027")!!.date)
        assertEquals(LocalDate.of(2027, 3, 12), read("12MAR27")!!.date)
        assertEquals(LocalDate.of(2027, 1, 3), read("Scad. 03 GEN")!!.date)
        assertEquals(LocalDate.of(2027, 3, 31), read("Da consumarsi preferibilmente entro fine: 03/2027")!!.date)
        assertEquals(LocalDate.of(2027, 6, 30), read("TMC 06.27")!!.date)
        assertEquals(LocalDate.of(2027, 2, 28), read("best before FEB 2027")!!.date)
        assertEquals(LocalDate.of(2026, 12, 29), read("scad 29 12 26")!!.date)
        assertNull(read("Latte intero 1 l, 3,6% grassi"))
    }

    @Test
    fun knowsUseByFromBestBefore() {
        assertEquals(FridgeKind.USE_BY, read("Da consumarsi entro il 28/12/2026")!!.kind)
        assertEquals(FridgeKind.BEST_BEFORE, read("Da consumarsi preferibilmente entro il 28/12/2026")!!.kind)
        assertEquals(FridgeKind.BEST_BEFORE, read("03/2027")!!.kind)
    }

    @Test
    fun productionDatesAndLotsLose() {
        assertEquals(LocalDate.of(2027, 1, 10), read("Prod. 10/12/2026 Scad. 10/01/2027")!!.date)
        assertEquals(LocalDate.of(2027, 1, 10), read("Scad. 10/01/2027 confezionato il 10/12/2026")!!.date)
        assertEquals(LocalDate.of(2026, 12, 30), read("L.22/11/26 da consumarsi entro 30/12/26")!!.date)
    }

    @Test
    fun fixesCameraMistakesInNumbers() {
        assertEquals("12/03/2027", ExpiryDateParser.fixDigits("12/O3/2O27"))
        assertEquals(LocalDate.of(2027, 3, 12), read("SCAD l2.O3.2027")!!.date)
        assertTrue(read("SCAD 12/03/2027")!!.confident)
    }

    @Test
    fun namesComeFromTheBiggestLine() {
        assertEquals("Mozzarella", ExpiryDateParser.guessName(listOf("MOZZARELLA" to 90, "Ingredienti: latte, sale" to 20, "Scad. 28/12/26" to 30, "125 g" to 40)))
        assertNull(ExpiryDateParser.guessName(listOf("12/03/2027" to 50)))
    }

    @Test
    fun typedDates() {
        assertEquals(LocalDate.of(2026, 12, 28), FridgeController.parseTyped("28/12/2026", today))
        assertEquals(LocalDate.of(2026, 12, 28), FridgeController.parseTyped("28/12/26", today))
        assertEquals(LocalDate.of(2027, 1, 3), FridgeController.parseTyped("3/1", today))
        assertEquals(LocalDate.of(2026, 12, 28), FridgeController.parseTyped("2026-12-28", today))
        assertNull(FridgeController.parseTyped("31/02/2027", today))
        assertNull(FridgeController.parseTyped("domani", today))
    }

    @Test
    fun slashesAppearWhileTypingOnTheNumberKeyboard() {
        fun type(keys: String) = keys.fold("") { text, key -> FridgeController.formatTyping(text, text + key) }
        assertEquals("28/", type("28"))
        assertEquals("28/12/2026", type("28122026"))
        assertEquals("28/12/2026", type("28/12/2026"))
        assertEquals("3/1/27", type("3.1-27"))
        assertEquals("28/12/2026", type("28122026999"))
        assertEquals("28", FridgeController.formatTyping("28/", "28"))
        assertEquals("2/12/2026", FridgeController.formatTyping("28/12/2026", "2/12/2026"))
        assertEquals("2026-12-28", FridgeController.formatTyping("", "2026-12-28"))
        assertEquals(LocalDate.of(2026, 12, 28), FridgeController.parseTyped(type("2812"), today))
    }

    private class FakeFridge : FridgeApi {
        val added = mutableListOf<FridgeRequest>()
        override suspend fun list() = FridgeList(added.mapIndexed { i, r -> FridgeItemInfo("$i", r.name!!, r.expires!!, r.kind!!) })
        override suspend fun add(item: FridgeRequest): FridgeList { added += item; return list() }
        override suspend fun update(id: String, item: FridgeRequest) = list()
        override suspend fun remove(id: String): FridgeList { added.removeAt(id.toInt()); return list() }
        override suspend fun product(barcode: String) =
            if (barcode == "8000000000001") ProductName(true, barcode, "Latte intero Latteria Finta") else ProductName(false, barcode)
    }

    @Test
    fun barcodeThenDateOnAnotherSide() = runBlocking {
        val api = FakeFridge()
        val c = FridgeController({ api }, { today })
        c.startScan()
        assertEquals(ScanStep.BOTH, c.state.value.scan!!.step)
        c.onBarcode("8000000000001")
        assertEquals("Latte intero Latteria Finta", c.state.value.scan!!.name)
        assertEquals(ScanStep.DATE, c.state.value.scan!!.step)
        assertTrue(c.state.value.scan!!.hint.contains("inquadra la data"))
        c.onText("Da consumarsi entro 28/12/26")
        assertNull(c.state.value.scan!!.date) // one frame is not enough
        c.onText("Da consumarsi entro 28/12/26")
        assertEquals(LocalDate.of(2026, 12, 28), c.state.value.scan!!.date)
        assertEquals(ScanStep.REVIEW, c.state.value.scan!!.step)
        c.saveScan()
        assertNull(c.state.value.scan)
        assertEquals(FridgeRequest("Latte intero Latteria Finta", "2026-12-28", "scadenza", "8000000000001"), api.added.single())
        assertEquals("Segnato Latte intero Latteria Finta, scade il 28 dicembre", c.state.value.notice)
    }

    @Test
    fun dateFirstAndUnknownBarcode() = runBlocking {
        val api = FakeFridge()
        val c = FridgeController({ api }, { today })
        c.startScan()
        repeat(2) { c.onText("TMC 03/2027") }
        assertEquals(ScanStep.BARCODE_OR_NAME, c.state.value.scan!!.step)
        c.onBarcode("8000000000002")
        assertTrue(c.state.value.scan!!.unknownProduct)
        c.saveScan()
        assertEquals("Scrivi cos'è (es. «latte»)", c.state.value.error)
        c.updateScan { it.copy(name = "Biscotti") }
        c.saveScan()
        assertEquals("tmc", api.added.single().kind)
        assertEquals("2027-03-31", api.added.single().expires)
    }

    @Test
    fun noBarcodeAndDateByHand() = runBlocking {
        val api = FakeFridge()
        val c = FridgeController({ api }, { today })
        c.startScan()
        c.retryDate(manual = true)
        c.onText("SCAD 12/03/2027"); c.onText("SCAD 12/03/2027")
        assertNull(c.state.value.scan!!.date) // writing by hand: the camera does not overwrite it
        assertTrue(c.setScanDate("30/12"))
        c.updateScan { it.copy(skipBarcode = true, name = "Uova") }
        assertEquals(ScanStep.REVIEW, c.state.value.scan!!.step)
        c.saveScan()
        assertEquals("2026-12-30", api.added.single().expires)
        c.finished(c.state.value.items.single())
        assertTrue(c.state.value.items.isEmpty())
        assertEquals("Tolto Uova", c.state.value.notice)
    }

    @Test
    fun scanRequestsOpenTheCamera() {
        listOf("Aurora, scansiona una confezione", "scannerizza la scatola", "aggiungi una scadenza", "nuova scadenza del frigo",
            "apri la fotocamera del frigo").forEach { assertTrue(FridgeController.isScanRequest(it), it) }
        listOf("aggiungi una scadenza al progetto tesi", "ho messo in frigo la mozzarella, scade il 28", "cosa scade prima?",
            "aggiungi la scadenza del 28 dicembre", "metti un promemoria per la scadenza della bolletta")
            .forEach { assertTrue(!FridgeController.isScanRequest(it), it) }
    }
}
