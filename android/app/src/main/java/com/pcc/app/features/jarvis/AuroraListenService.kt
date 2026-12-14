package com.pcc.app.features.jarvis

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import com.pcc.app.MainActivity
import com.pcc.app.PccApplication
import com.pcc.app.R

/**
 * Keeps "Aurora, svegliati" listening when the app is not on screen: a foreground service of type microphone with a
 * fixed notification ("Aurora ti ascolta", with a button to turn it off). The listening itself is the same as in the
 * app ([JarvisController] with the phone's speech recognizer); this service only tells Android the microphone is in use
 * on purpose, so it isn't cut off in the background.
 *
 * Android rules: a microphone service can only be started while the app is visible (Android 11+/14+), so it starts when
 * the app is opened, not when the phone boots, and keeps going after the app is left until it's turned off.
 */
class AuroraListenService : Service() {
    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val jarvis = (application as PccApplication).container.jarvis
        if (intent?.action == ACTION_TURN_OFF) {
            jarvis.setWakeWord(false) // also stops this service
            stopSelf()
            return START_NOT_STICKY
        }
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) { stopSelf(); return START_NOT_STICKY }
        try {
            ServiceCompat.startForeground(this, NOTIFICATION_ID, notification(),
                if (Build.VERSION.SDK_INT >= 30) ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE else 0)
        } catch (e: RuntimeException) { // not allowed now (started from the background): it starts again with the app
            Log.w("Aurora", "Listening service not started: ${e.message}")
            stopSelf()
            return START_NOT_STICKY
        }
        jarvis.setBackgroundListening(true)
        // Not restarted by the system after being killed: without the app visible Android wouldn't give it the microphone.
        return START_NOT_STICKY
    }

    override fun onDestroy() {
        (application as PccApplication).container.jarvis.setBackgroundListening(false)
        super.onDestroy()
    }

    private fun notification(): Notification {
        val nm = getSystemService(NotificationManager::class.java)
        if (nm.getNotificationChannel(CHANNEL) == null)
            nm.createNotificationChannel(NotificationChannel(CHANNEL, "Aurora in ascolto", NotificationManager.IMPORTANCE_LOW).apply {
                description = "Mostrata mentre Aurora aspetta \"Aurora, svegliati\""
                setShowBadge(false)
            })
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE)
        val off = PendingIntent.getService(this, 1, Intent(this, AuroraListenService::class.java).setAction(ACTION_TURN_OFF), PendingIntent.FLAG_IMMUTABLE)
        return NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_aurora_listen)
            .setContentTitle("Aurora ti ascolta")
            .setContentText("Di' \"Aurora, svegliati\" per parlarle")
            .setContentIntent(open)
            .addAction(0, "Disattiva", off)
            .setOngoing(true)
            .setSilent(true)
            .setCategory(NotificationCompat.CATEGORY_SERVICE)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .build()
    }

    companion object {
        private const val CHANNEL = "aurora_listen"
        private const val NOTIFICATION_ID = 4107
        private const val ACTION_TURN_OFF = "com.pcc.app.AURORA_OFF"

        /** Starts or stops the service to match the wake word setting. Call while the app is visible. */
        fun sync(context: Context, on: Boolean) {
            val intent = Intent(context, AuroraListenService::class.java)
            val canRecord = ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
            if (on && canRecord) {
                try { ContextCompat.startForegroundService(context, intent) } catch (e: RuntimeException) { Log.w("Aurora", "Listening service not started: ${e.message}") }
            } else context.stopService(intent)
        }
    }
}
