package com.pcc.core

import com.pcc.core.agent.PairedPc
import com.pcc.core.agent.Route
import com.pcc.core.agent.chooseRoute
import kotlinx.coroutines.runBlocking
import kotlin.test.Test
import kotlin.test.assertEquals

/** Which address the app uses for a PC, also after the router gave it a new one. Invented addresses only. */
class RouteTest {
    private val pc = PairedPc("Server di prova", "id-1", "192.168.1.10", 5287, certificateSha256 = "AB", remoteHost = "100.64.0.1")

    private fun route(vararg up: String, found: String? = null, of: PairedPc = pc) =
        runBlocking { chooseRoute(of, reachable = { it in up }, find = { found }) }

    @Test
    fun theHomeAddressWinsWhenItAnswers() = assertEquals(Route("192.168.1.10"), route("192.168.1.10", "100.64.0.1"))

    @Test
    fun aNewHomeAddressIsFoundAndRemembered() =
        assertEquals(Route("192.168.1.20", "192.168.1.20"), route("192.168.1.20", "100.64.0.1", found = "192.168.1.20"))

    @Test
    fun awayFromHomeTailscaleIsUsed() = assertEquals(Route("100.64.0.1"), route("100.64.0.1"))

    @Test
    fun anAnswerThatDoesNotProveItsIdentityIsIgnored() = assertEquals(Route("192.168.1.10"), route(found = "192.168.1.30"))

    @Test
    fun withoutAPinnedCertificateNothingIsSearched() =
        assertEquals(Route("192.168.1.10"), route("192.168.1.20", found = "192.168.1.20", of = pc.copy(certificateSha256 = null, remoteHost = null)))
}
