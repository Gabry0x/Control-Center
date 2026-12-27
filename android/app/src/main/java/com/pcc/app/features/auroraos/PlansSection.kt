package com.pcc.app.features.auroraos

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.Send
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.HudLabel
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * Piani in the Aurora OS tab: what to do now, the running session, the week and a box to tell Aurora something new.
 * On a wide screen (tablet) two columns; on a phone one.
 */
@Composable
fun PlansSection(online: Boolean) {
    val c = LocalContainer.current
    val plans = c.plans
    val state by plans.state.collectAsStateWithLifecycle()
    val ui by c.jarvis.ui.collectAsStateWithLifecycle()

    // A change made by voice or in the chat shows here too, and the countdown is checked with the PC now and then.
    LaunchedEffect(online, ui.lines.size) { if (online) plans.load() }
    LaunchedEffect(online, state.data.session?.blockId) { while (online && state.data.session != null) { delay(30_000); plans.load() } }

    if (!online) {
        Text("Collega il PC: i piani li tiene lui.", color = MaterialTheme.colorScheme.onSurfaceVariant)
        return
    }
    if (state.busy) LinearProgressIndicator(Modifier.fillMaxWidth())
    state.error?.let { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }
    state.notice?.let {
        PccCard(Modifier.fillMaxWidth().clickable { plans.dismissNotice() }) { Text(it, style = MaterialTheme.typography.bodyMedium) }
    }

    var input by rememberSaveable { mutableStateOf("") }
    var sent by rememberSaveable { mutableIntStateOf(-1) }
    val focus = remember { FocusRequester() }
    fun tell(text: String) {
        sent = ui.lines.size
        c.jarvis.submit(text)
    }
    fun change() {
        input = "Cambia il piano: "
        runCatching { focus.requestFocus() }
    }

    val main: @Composable () -> Unit = {
        Column(verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
            state.data.proposal?.let { p ->
                PlanProposalCard(p, state.busy, state.answered[p.id], active = true,
                    onConfirm = { c.scope.launch { plans.confirm(p.id) } }, onChange = ::change,
                    onCancel = { c.scope.launch { plans.cancel(p.id) } })
            }
            val session = state.data.session
            if (session != null) SessionCard(session, state.data.canRestore, state.busy,
                onDone = { c.scope.launch { plans.done(session.blockId) } }, onMoreTime = { c.scope.launch { plans.moreTime(session.blockId) } },
                onStuck = { tell("Sono bloccato su «${session.title}»: aiutami") }, onStop = { c.scope.launch { plans.stop() } },
                onRestore = { c.scope.launch { plans.restore() } })
            else state.data.next?.let { next ->
                NextCard(next, state.busy, onStart = { c.scope.launch { plans.start(next.blockId) } },
                    onDone = { c.scope.launch { plans.done(next.blockId) } }, onPostpone = { c.scope.launch { plans.postpone(next.blockId) } })
            }
            if (session == null && state.data.canRestore) OutlinedButton(onClick = { c.scope.launch { plans.restore() } }, enabled = !state.busy,
                modifier = Modifier.heightIn(min = 48.dp)) { Text("Rimetti il PC come prima") }
            state.data.warnings.forEach { Text(it, color = Tokens.warn, style = MaterialTheme.typography.bodyMedium) }

            PccCard(Modifier.fillMaxWidth()) {
                HudLabel("Nuovo piano o cambio")
                OutlinedTextField(input, { input = it }, Modifier.fillMaxWidth().padding(top = 6.dp).focusRequester(focus),
                    placeholder = { Text("Cosa devi fare, ed entro quando?") }, maxLines = 4,
                    trailingIcon = {
                        IconButton(enabled = input.isNotBlank(), onClick = { tell(input.trim()); input = "" }) { Icon(Icons.AutoMirrored.Rounded.Send, "Manda ad Aurora") }
                    })
                Text("Puoi anche dirlo a voce ad Aurora: «ho due ore e devo finire la relazione».",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 4.dp))
                val reply = if (sent >= 0) ui.lines.drop(sent).lastOrNull { it.role == "assistant" } else null
                reply?.let { Text(it.text, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.padding(top = 8.dp)) }
            }
        }
    }
    val list: @Composable () -> Unit = {
        Column(verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
            if (state.loaded && state.data.plans.isEmpty()) Text("Nessun piano aperto.", color = MaterialTheme.colorScheme.onSurfaceVariant)
            state.data.plans.forEach { PlanSummaryCard(it) }
        }
    }
    PlansColumns(main, list)
}
