package com.pcc.app.ui.components

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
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
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp

/**
 * Under a lesson: Aurora's hologram, the same as on her screen, next to the sentence she is saying. A tap on the words
 * shows, on a sheet from the bottom, everything she says on this slide ([script], a sentence per line), with the current one lit; pulling it down closes.
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun LessonDock(mode: AuroraMode, sentence: String, script: String, level: () -> Float, modifier: Modifier = Modifier) {
    var whole by remember { mutableStateOf(false) }
    val lit = MaterialTheme.colorScheme.onSurface
    val dim = MaterialTheme.colorScheme.onSurfaceVariant
    Column(modifier.padding(horizontal = 8.dp, vertical = 4.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            AuroraHologram(mode, level, Modifier.size(104.dp))
            val short = sentence.ifEmpty { if (mode == AuroraMode.LISTENING) "Ti ascolto" else if (mode == AuroraMode.THINKING) "Sto preparando la risposta" else "" }
            Column(Modifier.weight(1f).clickable(enabled = script.isNotEmpty()) { whole = true }.padding(start = 8.dp)) {
                if (short.isNotEmpty()) Text(short, style = MaterialTheme.typography.bodyMedium, maxLines = 3, overflow = TextOverflow.Ellipsis)
                if (script.isNotEmpty()) Text("Tocca per leggere tutto", style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.secondary, modifier = Modifier.padding(top = 4.dp))
            }
        }
    }
    // A sheet that comes up from the bottom; pulled down (or a tap outside, or Back) it closes.
    if (whole && script.isNotEmpty()) ModalBottomSheet(onDismissRequest = { whole = false },
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        Text(
            buildAnnotatedString {
                script.split('\n').forEach { line ->
                    val now = line == sentence
                    withStyle(SpanStyle(color = if (now) lit else dim, fontWeight = if (now) FontWeight.SemiBold else FontWeight.Normal)) { append("$line ") }
                }
            },
            style = MaterialTheme.typography.bodyLarge,
            modifier = Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(start = 24.dp, end = 24.dp, bottom = 32.dp),
        )
    }
}
