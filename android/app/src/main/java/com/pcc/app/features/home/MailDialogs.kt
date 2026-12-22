package com.pcc.app.features.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.pcc.core.home.MailDetail
import com.pcc.core.home.OverviewEvent
import com.pcc.core.home.OverviewMail
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import java.util.Locale

/*
 * What opens from the Posta and Calendario widgets: one email, the summary made on the PC, one appointment. Only drawing, as in DayCards.
 */

/** [detail] is null while the PC is reading the email; the header comes from the list in the meantime. */
@Composable
fun MailDetailDialog(mail: OverviewMail, detail: MailDetail?, onOpenGmail: () -> Unit, onDismiss: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(detail?.subject?.ifBlank { null } ?: mail.subject.ifBlank { "(senza oggetto)" }, style = MaterialTheme.typography.titleMedium) },
        text = {
            Column(Modifier.heightIn(max = 460.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text(listOf(detail?.from?.ifBlank { null } ?: mail.from, detail?.date?.ifBlank { null } ?: mail.date).filter { it.isNotBlank() }.joinToString("\n"),
                    style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                when {
                    detail == null -> Waiting("Apro l'email…")
                    detail.error != null -> Text(detail.error.orEmpty(), style = MaterialTheme.typography.bodyMedium)
                    else -> {
                        if (detail.attachments.isNotEmpty()) Text("Allegati: ${detail.attachments.joinToString(", ")}",
                            style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        SelectionContainer { Text(detail.body.ifBlank { "(email senza testo)" }, style = MaterialTheme.typography.bodyMedium) }
                    }
                }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Chiudi") } },
        dismissButton = { TextButton(onClick = onOpenGmail) { Text("Apri Gmail") } },
    )
}

/** [result] is (text, it worked); null while the PC's model is reading. */
@Composable
fun MailSummaryDialog(result: Pair<String, Boolean>?, onDismiss: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Riassunto delle email", style = MaterialTheme.typography.titleMedium) },
        text = {
            Column(Modifier.heightIn(max = 460.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Text("Fatto dal modello sul tuo PC: le email non vanno a nessun servizio online.",
                    style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                if (result == null) Waiting("Il PC sta leggendo le email, può volerci qualche minuto. Se chiudi, il riassunto si perde.")
                else SelectionContainer { Text(result.first, style = MaterialTheme.typography.bodyMedium) }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Chiudi") } },
    )
}

/** One appointment opened from the Calendario widget. */
@Composable
fun EventDialog(event: OverviewEvent, onOpenCalendar: () -> Unit, onDismiss: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(event.title, style = MaterialTheme.typography.titleMedium) },
        text = {
            Column(Modifier.heightIn(max = 460.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                val day = runCatching { LocalDate.parse(event.date).format(DateTimeFormatter.ofPattern("EEEE d MMMM", Locale.ITALIAN)) }.getOrDefault(event.date)
                val hours = event.time?.let { start -> start + (event.end?.let { " – $it" } ?: "") } ?: "Tutto il giorno"
                Text("${day.replaceFirstChar { it.titlecase(Locale.ITALIAN) }}\n$hours", style = MaterialTheme.typography.bodyMedium)
                event.place?.let { Text(it, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                event.details?.let { SelectionContainer { Text(it, style = MaterialTheme.typography.bodySmall) } }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Chiudi") } },
        dismissButton = { TextButton(onClick = onOpenCalendar) { Text("Apri Calendario") } },
    )
}

@Composable
private fun Waiting(text: String) {
    Row(horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.CenterVertically) {
        CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
        Text(text, style = MaterialTheme.typography.bodySmall)
    }
}
