package com.pcc.app.net

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.SocketTimeoutException

@Serializable
data class DiscoveredPc(val name: String, val agentId: String, val port: Int, val https: Boolean = true, val certificateSha256: String? = null, val host: String = "")

/** Broadcasts "PCC_DISCOVER_V1" on UDP 5288 and collects agent replies for [timeoutMs]. */
object Discovery {
    private val json = Json { ignoreUnknownKeys = true }

    suspend fun scan(timeoutMs: Int = 2000): List<DiscoveredPc> = withContext(Dispatchers.IO) {
        val found = linkedMapOf<String, DiscoveredPc>()
        DatagramSocket().use { socket ->
            socket.broadcast = true
            socket.soTimeout = 300
            val probe = "PCC_DISCOVER_V1".toByteArray()
            socket.send(DatagramPacket(probe, probe.size, InetAddress.getByName("255.255.255.255"), 5288))
            val deadline = System.currentTimeMillis() + timeoutMs
            val buf = ByteArray(2048)
            while (System.currentTimeMillis() < deadline) {
                val packet = DatagramPacket(buf, buf.size)
                try { socket.receive(packet) } catch (_: SocketTimeoutException) { continue }
                val pc = runCatching { json.decodeFromString(DiscoveredPc.serializer(), String(packet.data, 0, packet.length)) }.getOrNull() ?: continue
                found[pc.agentId] = pc.copy(host = packet.address.hostAddress ?: "")
            }
        }
        found.values.toList()
    }
}
