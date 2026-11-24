package com.pcc.app.features.jarvis

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.os.IBinder
import android.provider.Settings
import android.util.Log
import androidx.core.app.NotificationCompat
import com.pcc.app.MainActivity
import com.pcc.app.PccApplication
import com.pcc.app.R
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

class JarvisWakeService : Service() {
    companion object {
        const val ACTION_OPEN_JARVIS = "com.pcc.app.OPEN_JARVIS"
        private const val ACTION_STOP = "com.pcc.app.STOP_JARVIS_WAKE"
        private const val CHANNEL = "jarvis_wake"
        private const val NOTIFICATION_ID = 2101
        private val _running = MutableStateFlow(false)
        val running = _running.asStateFlow()
        private val _error = MutableStateFlow<String?>(null)
        val error = _error.asStateFlow()
    }

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var collector: Job? = null

    override fun onCreate() {
        super.onCreate()
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(NotificationChannel(CHANNEL, "JARVIS in background", NotificationManager.IMPORTANCE_LOW))
        try {
            startForeground(NOTIFICATION_ID, notification("In attesa del PC. Tocca per aprire JARVIS."))
        } catch (e: SecurityException) {
            Log.e("JarvisWakeService", "Could not start foreground service", e)
            _error.value = "Impossibile avviare il servizio JARVIS: ${e.message}"
            stopSelf()
            return
        }
        _error.value = null
        _running.value = true
        val container = (application as PccApplication).container
        collector = scope.launch {
            container.events.jarvisEvents.collect { (type, _) ->
                if (type != "voice_wake") return@collect
                manager.notify(NOTIFICATION_ID, notification("JARVIS è stato attivato. Tocca per aprire la chat."))
                if (!Settings.canDrawOverlays(this@JarvisWakeService)) {
                    Log.w("JarvisWakeService", "Overlay permission revoked; use the notification to open JARVIS")
                    return@collect
                }
                try {
                    startActivity(openIntent())
                } catch (e: SecurityException) {
                    Log.w("JarvisWakeService", "Could not open JARVIS; use the notification", e)
                }
            }
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (!_running.value) return START_NOT_STICKY
        if (intent?.action == ACTION_STOP) { stopSelf(); return START_NOT_STICKY }
        return START_STICKY
    }

    private fun openIntent() = Intent(this, MainActivity::class.java).apply {
        action = ACTION_OPEN_JARVIS
        addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP)
    }

    private fun notification(text: String): Notification {
        val open = PendingIntent.getActivity(this, 0, openIntent(), PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
        val stop = PendingIntent.getService(this, 1, Intent(this, JarvisWakeService::class.java).setAction(ACTION_STOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
        return NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(R.mipmap.ic_launcher)
            .setContentTitle("Apertura automatica JARVIS")
            .setContentText(text)
            .setContentIntent(open)
            .setOngoing(true)
            .addAction(0, "Disattiva", stop)
            .build()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onDestroy() {
        _running.value = false
        collector?.cancel()
        scope.cancel()
        super.onDestroy()
    }
}
