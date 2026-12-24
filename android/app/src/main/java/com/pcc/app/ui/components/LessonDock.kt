package com.pcc.app.ui.components

import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp

/** Under a lesson: Aurora's hologram, the same as on her screen, next to the sentence she is saying. */
@Composable
fun LessonDock(mode: AuroraMode, sentence: String, level: () -> Float, modifier: Modifier = Modifier) {
    Row(modifier.padding(horizontal = 8.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        AuroraHologram(mode, level, Modifier.size(128.dp))
        Text(sentence.ifEmpty { if (mode == AuroraMode.LISTENING) "Ti ascolto" else if (mode == AuroraMode.THINKING) "Sto preparando la risposta" else "" },
            style = MaterialTheme.typography.bodyMedium,
            modifier = Modifier.weight(1f).padding(start = 8.dp).heightIn(max = 112.dp).verticalScroll(rememberScrollState()))
    }
}
