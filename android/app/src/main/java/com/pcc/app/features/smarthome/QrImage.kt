package com.pcc.app.features.smarthome

import android.graphics.BitmapFactory
import android.util.Base64
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap

/** PNG (base64) sent by the agent → image, or null when it cannot be decoded. */
internal fun qrImage(pngBase64: String?): ImageBitmap? = try {
    val bytes = Base64.decode(pngBase64 ?: return null, Base64.DEFAULT)
    BitmapFactory.decodeByteArray(bytes, 0, bytes.size)?.asImageBitmap()
} catch (e: IllegalArgumentException) { null }
