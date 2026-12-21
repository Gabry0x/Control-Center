package com.pcc.app.net

import com.pcc.core.net.HttpRequest
import com.pcc.core.net.HttpResponse
import com.pcc.core.net.HttpTransport
import kotlinx.coroutines.suspendCancellableCoroutine
import okhttp3.Call
import okhttp3.Callback
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/** Core HttpTransport over OkHttp; cancelling the coroutine cancels the call. */
class OkHttpTransport(private val client: OkHttpClient) : HttpTransport {
    override suspend fun send(request: HttpRequest): HttpResponse {
        val body = request.body?.toRequestBody((request.headers["Content-Type"] ?: "application/json").toMediaType())
        val builder = Request.Builder().url(request.url).method(request.method, body ?: if (request.method in setOf("POST", "PUT")) ByteArray(0).toRequestBody() else null)
        request.headers.forEach { (k, v) -> if (!k.equals("Content-Type", true)) builder.header(k, v) }
        // A slow answer (a model on the PC still loading) sends nothing for minutes: the request's own limit must rule,
        // not the client's shorter read timeout.
        val call = client.newBuilder().callTimeout(request.timeoutMs, TimeUnit.MILLISECONDS)
            .readTimeout(maxOf(request.timeoutMs, client.readTimeoutMillis.toLong()), TimeUnit.MILLISECONDS)
            .build().newCall(builder.build())
        return suspendCancellableCoroutine { cont ->
            cont.invokeOnCancellation { call.cancel() }
            call.enqueue(object : Callback {
                override fun onFailure(call: Call, e: IOException) { if (cont.isActive) cont.resumeWithException(e) }
                override fun onResponse(call: Call, response: Response) {
                    response.use { r -> cont.resume(HttpResponse(r.code, r.body?.string().orEmpty(), r.headers.toMap())) }
                }
            })
        }
    }
}
