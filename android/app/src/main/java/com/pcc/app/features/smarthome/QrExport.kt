package com.pcc.app.features.smarthome

import android.content.ClipData
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Rect
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.core.content.FileProvider
import java.io.File

/** Gets the Smart Life login QR off this screen, so one phone is enough: another screen or the gallery. */
private fun framed(qr: ImageBitmap): Bitmap {
    val out = Bitmap.createBitmap(720, 720, Bitmap.Config.ARGB_8888)
    Canvas(out).apply {
        drawColor(Color.WHITE)
        // No filtering: the QR modules must stay sharp.
        drawBitmap(qr.asAndroidBitmap().copy(Bitmap.Config.ARGB_8888, false), null, Rect(48, 48, 672, 672), null)
    }
    return out
}

internal fun shareQr(context: Context, qr: ImageBitmap): Boolean = runCatching {
    val file = File(File(context.cacheDir, "qr").apply { mkdirs() }, "smartlife-qr.png")
    file.outputStream().use { framed(qr).compress(Bitmap.CompressFormat.PNG, 100, it) }
    val uri = FileProvider.getUriForFile(context, context.packageName + ".updates", file)
    val send = Intent(Intent.ACTION_SEND).setType("image/png").putExtra(Intent.EXTRA_STREAM, uri)
        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
    send.clipData = ClipData.newRawUri("QR Smart Life", uri)
    context.startActivity(Intent.createChooser(send, "Invia il QR").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
}.isSuccess

/** Saves to Pictures without any permission (Android 10+); false when the phone cannot. */
internal fun saveQr(context: Context, qr: ImageBitmap): Boolean {
    if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return false
    return runCatching {
        val values = ContentValues().apply {
            put(MediaStore.Images.Media.DISPLAY_NAME, "smartlife-qr-${System.currentTimeMillis()}.png")
            put(MediaStore.Images.Media.MIME_TYPE, "image/png")
            put(MediaStore.Images.Media.RELATIVE_PATH, Environment.DIRECTORY_PICTURES)
        }
        val resolver = context.contentResolver
        val uri = resolver.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, values)!!
        resolver.openOutputStream(uri)!!.use { check(framed(qr).compress(Bitmap.CompressFormat.PNG, 100, it)) }
    }.isSuccess
}
