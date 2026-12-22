package com.pcc.app.features.jarvis

import android.Manifest
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import com.pcc.app.MainActivity
import com.pcc.app.R
import com.pcc.core.jarvis.JarvisConfirmation

/**
 * A notification for a question Aurora asks while the user may not be looking at the app: "the request contains
 * sensitive data and ChatGPT is not available, may I use Gemini?". Tapping it opens the app, where the confirmation
 * dialog answers it (no answer within 2 minutes = no). Only shown for those questions, not for every risky action.
 */
object AuroraNotices {
    private const val CHANNEL = "aurora_questions"

    fun confirmation(context: Context, request: JarvisConfirmation) {
        if (request.title != "Dati sensibili") return
        if (Build.VERSION.SDK_INT >= 33 && ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) return
        val nm = context.getSystemService(NotificationManager::class.java)
        if (nm.getNotificationChannel(CHANNEL) == null)
            nm.createNotificationChannel(NotificationChannel(CHANNEL, "Domande di Aurora", NotificationManager.IMPORTANCE_HIGH).apply {
                description = "Quando Aurora ha bisogno del tuo sì, per esempio prima di mandare dati sensibili a un altro servizio"
            })
        val open = PendingIntent.getActivity(context, request.id.hashCode(), Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val n = NotificationCompat.Builder(context, CHANNEL)
            .setSmallIcon(R.drawable.ic_aurora_listen)
            .setContentTitle("Aurora: dati sensibili")
            .setContentText("La richiesta contiene dati sensibili. Tocca per decidere se continuare.")
            .setStyle(NotificationCompat.BigTextStyle().bigText(request.message))
            .setContentIntent(open)
            .setAutoCancel(true)
            .setTimeoutAfter(120_000)
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setCategory(NotificationCompat.CATEGORY_MESSAGE)
            .build()
        runCatching { NotificationManagerCompat.from(context).notify(request.id.hashCode(), n) }
    }
}
