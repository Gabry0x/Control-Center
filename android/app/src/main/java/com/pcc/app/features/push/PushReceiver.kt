package com.pcc.app.features.push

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
import com.google.firebase.messaging.FirebaseMessagingService
import com.google.firebase.messaging.RemoteMessage
import com.pcc.app.MainActivity
import com.pcc.app.PccApplication
import com.pcc.app.R
import com.pcc.app.net.ConnectionState
import com.pcc.core.push.PushCrypto
import com.pcc.core.push.PushPayload

/**
 * Receives the PC's notifications from Firebase, also with the app closed, decrypts them with this phone's key and
 * shows them on the channel of their kind (each one can be silenced from Android's settings too).
 */
class PushReceiver : FirebaseMessagingService() {
    private val container get() = (application as PccApplication).container

    override fun onNewToken(token: String) = container.push.onNewToken(token)

    override fun onMessageReceived(message: RemoteMessage) {
        val data = message.data["e"] ?: return
        val payload = container.push.keys().firstNotNullOfOrNull { key -> runCatching { PushCrypto.decrypt(key, data) }.getOrNull() }
        if (payload == null) { container.diagnostics.info("push", "Notifica ricevuta ma non decifrabile (PC non abbinato a questo telefono?)"); return }
        // Aurora's questions are already on screen while the app is connected to the PC.
        if (payload.kind == PushNotices.QUESTION && container.events.state.value == ConnectionState.CONNECTED) return
        PushNotices.show(this, payload)
    }
}

object PushNotices {
    const val REMINDER = "reminder"; const val BRIEFING = "briefing"; const val RESEARCH = "research"; const val QUESTION = "question"
    const val MAIL = "mail"; const val CALENDAR = "calendar"; const val FRIDGE = "fridge"
    /** "Mandamelo sul telefono": a text from Aurora, with a Copy button. */
    const val NOTE = "note"

    private data class Channel(val id: String, val name: String, val description: String, val importance: Int)

    private fun channel(kind: String) = when (kind) {
        BRIEFING -> Channel("push_briefing", "Briefing del mattino", "Meteo, appuntamenti ed email all'ora che scegli", NotificationManager.IMPORTANCE_DEFAULT)
        RESEARCH -> Channel("push_research", "Ricerche pronte", "Quando una ricerca lunga di Aurora è finita", NotificationManager.IMPORTANCE_DEFAULT)
        QUESTION -> Channel("aurora_questions", "Domande di Aurora", "Quando Aurora ha bisogno del tuo sì, per esempio prima di mandare dati sensibili a un altro servizio", NotificationManager.IMPORTANCE_HIGH)
        MAIL -> Channel("push_mail", "Email importanti", "Nuove email che Gmail segna come importanti", NotificationManager.IMPORTANCE_DEFAULT)
        FRIDGE -> Channel("push_fridge", "Scadenze del frigo", "Il cibo che sta per scadere, una volta al giorno", NotificationManager.IMPORTANCE_DEFAULT)
        NOTE -> Channel("push_notes", "Da Aurora", "Quello che chiedi ad Aurora di mandarti sul telefono («mandamelo sul telefono»)", NotificationManager.IMPORTANCE_HIGH)
        CALENDAR -> Channel("push_calendar", "Appuntamenti", "Poco prima che inizi un appuntamento del calendario", NotificationManager.IMPORTANCE_HIGH)
        else -> Channel("push_reminders", "Promemoria e timer", "I promemoria e i timer che chiedi ad Aurora", NotificationManager.IMPORTANCE_HIGH)
    }

    fun canShow(context: Context) = Build.VERSION.SDK_INT < 33 ||
        ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED

    fun show(context: Context, p: PushPayload) {
        if (!canShow(context)) return
        val ch = channel(p.kind)
        val nm = context.getSystemService(NotificationManager::class.java)
        if (nm.getNotificationChannel(ch.id) == null)
            nm.createNotificationChannel(NotificationChannel(ch.id, ch.name, ch.importance).apply { description = ch.description })
        val id = p.tag.ifEmpty { p.kind + p.at }.hashCode()
        val open = PendingIntent.getActivity(context, id, Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val n = NotificationCompat.Builder(context, ch.id)
            .setSmallIcon(R.drawable.ic_aurora_listen)
            .setContentTitle(p.title)
            .setContentText(p.body)
            .setStyle(NotificationCompat.BigTextStyle().bigText(p.body))
            .setContentIntent(open)
            .setAutoCancel(true)
            .setWhen(if (p.at > 0) p.at else System.currentTimeMillis())
            .setShowWhen(true)
            .setPriority(if (ch.importance >= NotificationManager.IMPORTANCE_HIGH) NotificationCompat.PRIORITY_HIGH else NotificationCompat.PRIORITY_DEFAULT)
            .setCategory(when (p.kind) {
                REMINDER -> NotificationCompat.CATEGORY_REMINDER
                CALENDAR -> NotificationCompat.CATEGORY_EVENT
                MAIL -> NotificationCompat.CATEGORY_EMAIL
                QUESTION -> NotificationCompat.CATEGORY_MESSAGE
                else -> NotificationCompat.CATEGORY_STATUS
            })
            .apply { if (p.kind == QUESTION) setTimeoutAfter(120_000) }
            .apply {
                if (p.kind == NOTE) {
                    setAutoCancel(false) // stays until copied or swiped away
                    val copy = PendingIntent.getBroadcast(context, id, Intent(context, CopyNoteReceiver::class.java)
                        .putExtra(CopyNoteReceiver.TEXT, p.body).putExtra(CopyNoteReceiver.ID, id),
                        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
                    addAction(0, "Copia", copy)
                }
            }
            .build()
        runCatching { NotificationManagerCompat.from(context).notify(id, n) }
    }
}

/** The "Copia" button of a text Aurora sent: copies it and closes the notification (Android confirms the copy itself). */
class CopyNoteReceiver : android.content.BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val text = intent.getStringExtra(TEXT) ?: return
        val clipboard = context.getSystemService(android.content.ClipboardManager::class.java) ?: return
        clipboard.setPrimaryClip(android.content.ClipData.newPlainText("Aurora", text))
        if (Build.VERSION.SDK_INT < 33) android.widget.Toast.makeText(context, "Copiato", android.widget.Toast.LENGTH_SHORT).show()
        NotificationManagerCompat.from(context).cancel(intent.getIntExtra(ID, 0))
    }

    companion object { const val TEXT = "text"; const val ID = "id" }
}
