package com.pcc.app.ui.components

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp

/**
 * Under a lesson: Aurora's hologram, the same as on her screen, next to the sentence she is saying. A tap on the words
 * shows everything she says on this slide ([script], a sentence per line), with the current one lit; another tap closes.
 */
@Composable
fun LessonDock(mode: AuroraMode, sentence: String, script: String, level: () -> Float, modifier: Modifier = Modifier) {
    var whole by remember { mutableStateOf(false) }
    val lit = MaterialTheme.colorScheme.onSurface
    val dim = MaterialTheme.colorScheme.onSurfaceVariant
    Column(modifier.padding(horizontal = 8.dp, vertical = 4.dp)) {
        if (whole && script.isNotEmpty()) Text(
            buildAnnotatedString {
                script.split('\n').forEach { line ->
                    val now = line == sentence
                    withStyle(SpanStyle(color = if (now) lit else dim, fontWeight = if (now) FontWeight.SemiBold else FontWeight.Normal)) { append("$line ") }
                }
            },
            style = MaterialTheme.typography.bodyLarge,
            modifier = Modifier.heightIn(max = 280.dp).verticalScroll(rememberScrollState()).clickable { whole = false }.padding(8.dp),
        )
        Row(verticalAlignment = Alignment.CenterVertically) {
            AuroraHologram(mode, level, Modifier.size(104.dp))
            val short = sentence.ifEmpty { if (mode == AuroraMode.LISTENING) "Ti ascolto" else if (mode == AuroraMode.THINKING) "Sto preparando la risposta" else "" }
            Column(Modifier.weight(1f).clickable(enabled = script.isNotEmpty()) { whole = !whole }.padding(start = 8.dp)) {
                if (!whole && short.isNotEmpty()) Text(short, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.heightIn(max = 72.dp))
                if (script.isNotEmpty()) Text(if (whole) "Chiudi il testo" else "Tocca per leggere tutto", style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.secondary, modifier = Modifier.padding(top = 4.dp))
            }
        }
    }
}
