package com.pcc.app.data

import android.content.Context
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.core.content.FileProvider
import com.pcc.app.net.AgentHttp
import com.pcc.core.agent.AgentClient
import com.pcc.core.agent.DownloadResponse
import com.pcc.core.agent.DownloadSource
import com.pcc.core.agent.downloadResumable
import com.pcc.core.agent.PairedPc
import com.pcc.core.agent.UpdateStatus
import kotlinx.coroutines.delay
import com.pcc.core.agent.isNewerVersion
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.withContext
import okhttp3.OkHttpClient
import okhttp3.Protocol
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

private const val RELEASES = "https://github.com/Gabry0x/Control-Center/releases/download"
private val RELEASE_VERSION = Regex("""\d+\.\d+\.\d+""")

/**
 * App updates. The agent says which release is new; the APK comes straight from the public GitHub release (no
 * credential), or, when GitHub is unreachable, from the agent over the paired, certificate-pinned connection
 * (GET /api/v1/update/apk). A dropped download goes on from where it stopped.
 * Android always asks the user to confirm the installation; the APK must be signed with the same key as the installed app.
 */
class AppUpdater(private val context: Context, private val log: DiagnosticsLog) {
    private val _status = MutableStateFlow<UpdateStatus?>(null)
    /** Last status reported by the agent (null until the first successful request). */
    val status: StateFlow<UpdateStatus?> = _status.asStateFlow()

    private val _progress = MutableStateFlow<Float?>(null)
    /** Download progress 0..1 while the APK is being downloaded, otherwise null. */
    val progress: StateFlow<Float?> = _progress.asStateFlow()

    /** Version shown to the user in the update dialog until they choose "Later" (one reminder per app start). */
    val dismissed = MutableStateFlow<String?>(null)

    val installedVersion: String = runCatching { packageInfo(0).versionName }.getOrNull() ?: "0.0.0"

    fun appUpdateAvailable(s: UpdateStatus? = _status.value): Boolean = isNewerVersion(s?.apkVersion, installedVersion)

    suspend fun refresh(agent: AgentClient): Result<UpdateStatus> = runCatching { agent.updateStatus() }
        .onSuccess { _status.value = it }
        .onFailure { log.info("update", "Cannot read the update status: ${it.message}") }

    /** Asks for a check; while the agent is still downloading, asks again every few seconds (up to 15 minutes). */
    suspend fun check(agent: AgentClient): Result<UpdateStatus> = runCatching {
        var status = agent.checkUpdates()
        _status.value = status
        var tries = 0
        while (status.checking && tries++ < 180) {
            delay(5_000)
            status = agent.updateStatus()
            _status.value = status
        }
        status
    }

    suspend fun installAgent(agent: AgentClient): Result<Unit> = runCatching { agent.installAgentUpdate(); Unit }

    /**
     * Downloads the APK from the agent and opens the Android installer. The first time Android may send the user to
     * "Install unknown apps" for this app: they allow it, come back and tap Update again.
     */
    suspend fun downloadAndInstall(agent: AgentClient, pc: PairedPc, token: String): Result<String> = runCatching {
        if (Build.VERSION.SDK_INT >= 26 && !context.packageManager.canRequestPackageInstalls()) {
            context.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${context.packageName}")).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            return@runCatching "Consenti «Installa app sconosciute» per PC Control Center, poi torna qui e tocca di nuovo Aggiorna."
        }
        val file = download(agent, pc, token)
        runCatching { checkSignature(file) }.onFailure { file.delete() }.getOrThrow()
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.updates", file)
        context.startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, "application/vnd.android.package-archive")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK))
        log.info("update", "Installer opened for ${_status.value?.apkVersion}")
        "Conferma l'installazione nella finestra di Android."
    }

    private suspend fun download(agent: AgentClient, pc: PairedPc, token: String): File = withContext(Dispatchers.IO) {
        val status = _status.value
        val version = status?.apkVersion
        val dir = File(context.cacheDir, "updates").apply { mkdirs() }
        val target = File(dir, "PcControlCenter-${version ?: "update"}.apk")
        // Only the pieces of other versions go: this one's is what a new attempt resumes from.
        dir.listFiles()?.filter { version == null || !it.name.startsWith(target.name) }?.forEach { it.delete() }

        // No HTTP/2 ping: on a slow link the answer queues behind the file and the ping kills the download.
        // A connection that sends nothing for 30 s is dropped and the download resumed on a new one.
        fun OkHttpClient.forDownload() = newBuilder().protocols(listOf(Protocol.HTTP_1_1))
            .pingInterval(0, TimeUnit.SECONDS).readTimeout(30, TimeUnit.SECONDS).build()

        val fromPc = source(AgentHttp.client(pc.certificateSha256).forDownload(), agent.apkUrl, token)
        val fromGitHub = version?.takeIf { RELEASE_VERSION.matches(it) }?.let {
            source(AgentHttp.public.forDownload(), "$RELEASES/v$it/PcControlCenter-$it.apk", null)
        }
        _progress.value = 0f
        try {
            downloadResumable(listOfNotNull(fromGitHub, fromPc), target, status?.apkSize, { _progress.value = it })
        } catch (e: IOException) {
            log.info("update", "Download failed: ${e.message}")
            throw IOException("Download interrotto (${e.message}). Tocca di nuovo Aggiorna: riprende da dove si era fermato.")
        } finally {
            _progress.value = null
        }
    }

    private fun source(client: OkHttpClient, url: String, token: String?) = DownloadSource { offset ->
        val request = Request.Builder().url(url).apply {
            token?.let { header("Authorization", "Bearer $it") }
            if (offset > 0) header("Range", "bytes=$offset-")
        }.build()
        val res = client.newCall(request).execute()
        val body = res.body ?: run { res.close(); throw IOException("Risposta vuota") }
        val total = if (res.code == 206) res.header("Content-Range")?.substringAfterLast('/')?.toLongOrNull()
            else body.contentLength().takeIf { it > 0 }
        DownloadResponse(res.code, total, body.byteStream())
    }

    /** Android refuses an update signed with another key with a vague "App not installed": explain it instead. */
    private fun checkSignature(apk: File) {
        val flags = if (Build.VERSION.SDK_INT >= 28) PackageManager.GET_SIGNING_CERTIFICATES else @Suppress("DEPRECATION") PackageManager.GET_SIGNATURES
        val archive = context.packageManager.getPackageArchiveInfo(apk.path, flags) ?: throw IOException("Il file scaricato non è un APK valido")
        if (archive.packageName != context.packageName) throw IOException("L'APK non è PC Control Center (${archive.packageName})")
        val mine = signatures(packageInfo(flags))
        val theirs = signatures(archive)
        if (mine.isNotEmpty() && theirs.isNotEmpty() && mine.intersect(theirs).isEmpty())
            throw IOException("Questo APK è firmato con un'altra chiave: Android non può aggiornare l'app sopra quella installata. " +
                "Disinstalla l'app una volta e installa l'APK della release; dagli aggiornamenti successivi funzionerà da qui.")
    }

    @Suppress("DEPRECATION")
    private fun signatures(info: PackageInfo): Set<String> {
        val raw = if (Build.VERSION.SDK_INT >= 28) info.signingInfo?.let { if (it.hasMultipleSigners()) it.apkContentsSigners else it.signingCertificateHistory } else info.signatures
        return raw.orEmpty().map { sig -> MessageDigest.getInstance("SHA-256").digest(sig.toByteArray()).joinToString("") { "%02x".format(it) } }.toSet()
    }

    @Suppress("DEPRECATION")
    private fun packageInfo(flags: Int): PackageInfo =
        if (Build.VERSION.SDK_INT >= 33) context.packageManager.getPackageInfo(context.packageName, PackageManager.PackageInfoFlags.of(flags.toLong()))
        else context.packageManager.getPackageInfo(context.packageName, flags)
}
