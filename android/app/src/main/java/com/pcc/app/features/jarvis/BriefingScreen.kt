package com.pcc.app.features.jarvis

import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.AuroraHeardText
import com.pcc.app.ui.components.AuroraHologram
import com.pcc.app.ui.components.AuroraMode
import com.pcc.app.ui.components.AuroraSpokenText
import com.pcc.app.ui.components.BriefingView
import com.pcc.core.home.BriefingReveal
import com.pcc.core.home.BriefingShown
import kotlinx.coroutines.launch

/** "Che abbiamo oggi?": the briefing's information appears as Aurora says it. */
@Composable
fun BriefingScreen(onBack: () -> Unit) {
    val c = LocalContainer.current
    val briefing by c.jarvis.briefing.collectAsStateWithLifecycle()
    val speech by c.jarvis.voice.speech.collectAsStateWithLifecycle()
    val speaking by c.jarvis.voice.speaking.collectAsStateWithLifecycle()
    val asking by c.jarvis.asking.collectAsStateWithLifecycle()
    val ears by c.jarvis.ears.collectAsStateWithLifecycle()
    val heard by c.jarvis.heard.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    val listening = ears == JarvisController.Ears.REQUEST
    // Only the words of this answer count, not what she was saying before.
    val answer = speech?.takeIf { it.id != briefing?.speechBefore }
    val cards = briefing?.cards
    val shown = remember(cards, answer?.revealed, answer?.finished, asking) {
        if (cards == null) BriefingShown()
        else BriefingReveal.of(cards, answer?.text?.take(answer.revealed).orEmpty(), finished = answer?.finished == true && !asking)
    }
    val mode = when {
        listening -> AuroraMode.LISTENING
        speaking -> AuroraMode.SPEAKING
        asking -> AuroraMode.THINKING
        else -> AuroraMode.STANDBY
    }
    val currentMode by rememberUpdatedState(mode)
    val level: () -> Float = remember {
        { when (currentMode) { AuroraMode.LISTENING -> c.jarvis.micLevel.value; AuroraMode.SPEAKING -> c.jarvis.voice.level.value; else -> 0f } }
    }
    BriefingView(
        cards, shown, speaking, onBack, onStop = { scope.launch { c.jarvis.stop() } },
        orb = { AuroraHologram(mode, level, it) },
    ) {
        if (listening) AuroraHeardText(heard, Modifier.padding(horizontal = 16.dp), fontSize = 18.sp)
        else AuroraSpokenText(answer, Modifier.fillMaxWidth().padding(horizontal = 8.dp), fontSize = 18.sp)
    }
}
