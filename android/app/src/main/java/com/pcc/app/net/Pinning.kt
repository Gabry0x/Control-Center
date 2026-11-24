package com.pcc.app.net

import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager
import okhttp3.OkHttpClient
import java.util.concurrent.TimeUnit

/**
 * The agent uses a self-signed certificate. Trust is established by pinning its SHA-256 fingerprint:
 * taken from the pairing QR code, or trust-on-first-use during manual pairing (shown to the user).
 * Afterwards any other certificate is rejected, so the hostname check is not needed.
 */
class PinningTrustManager(private val expectedSha256: String?, private val onSeen: (String) -> Unit = {}) : X509TrustManager {
    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) = throw CertificateException("Client certificates not supported")

    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        val leaf = chain?.firstOrNull() ?: throw CertificateException("No certificate")
        val fp = sha256(leaf.encoded)
        onSeen(fp)
        if (expectedSha256 != null && !fp.equals(expectedSha256, ignoreCase = true))
            throw CertificateException("The PC's certificate changed (expected ${expectedSha256.take(16)}…, got ${fp.take(16)}…). Pair again if you reinstalled the agent.")
    }

    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()

    companion object {
        fun sha256(bytes: ByteArray): String = MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02X".format(it) }
    }
}

object AgentHttp {
    /** [expectedSha256] = null only during pairing (trust on first use; the fingerprint is reported to [onSeen]). */
    fun client(expectedSha256: String?, onSeen: (String) -> Unit = {}): OkHttpClient {
        val tm = PinningTrustManager(expectedSha256, onSeen)
        val ssl = SSLContext.getInstance("TLS").apply { init(null, arrayOf(tm), SecureRandom()) }
        return OkHttpClient.Builder()
            .sslSocketFactory(ssl.socketFactory, tm)
            .hostnameVerifier { _, _ -> true } // identity is verified by the pinned fingerprint
            .connectTimeout(5, TimeUnit.SECONDS)
            .readTimeout(90, TimeUnit.SECONDS)
            .pingInterval(20, TimeUnit.SECONDS)
            .build()
    }

    /** Standard TLS client for cloud AI providers and Ollama. */
    val public: OkHttpClient by lazy {
        OkHttpClient.Builder().connectTimeout(10, TimeUnit.SECONDS).readTimeout(300, TimeUnit.SECONDS).build()
    }
}
