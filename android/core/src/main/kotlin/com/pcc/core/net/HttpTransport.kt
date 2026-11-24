package com.pcc.core.net

/** Minimal HTTP abstraction so the core stays platform-neutral (OkHttp on Android, fakes in tests). */
interface HttpTransport {
    suspend fun send(request: HttpRequest): HttpResponse
}

data class HttpRequest(
    val method: String,
    val url: String,
    val headers: Map<String, String> = emptyMap(),
    val body: String? = null,
    val timeoutMs: Long = 30_000,
)

data class HttpResponse(val status: Int, val body: String, val headers: Map<String, String> = emptyMap()) {
    val isSuccess get() = status in 200..299
}

class HttpException(val status: Int, message: String) : Exception(message)
