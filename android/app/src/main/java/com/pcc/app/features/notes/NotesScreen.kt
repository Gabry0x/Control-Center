package com.pcc.app.features.notes

import android.widget.Toast
import androidx.activity.compose.BackHandler
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.features.auroraos.MemorySection
import com.pcc.app.net.ConnectionState
import com.pcc.app.ui.components.NotesView
import com.pcc.core.net.HttpException
import kotlinx.coroutines.launch

/** The graph of Aurora's notes; the text of a note is read from the PC only when it is picked. */
@Composable
fun NotesScreen() {
    val c = LocalContainer.current
    val data by c.home.state.collectAsStateWithLifecycle()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    var selected by rememberSaveable { mutableStateOf<String?>(null) }
    val requested by c.noteRequest.collectAsStateWithLifecycle()
    LaunchedEffect(requested) { requested?.let { selected = it; c.noteRequest.value = null } }
    BackHandler(enabled = selected != null) { selected = null }
    LaunchedEffect(connection) { if (connection == ConnectionState.CONNECTED) c.home.refresh(force = true) }
    val text by produceState<String?>(null, selected) {
        val id = selected ?: run { value = null; return@produceState }
        value = null
        value = runCatching { c.agent()?.memory?.note(id)?.text }.getOrElse { e ->
            // Renamed or removed since the graph was read (e.g. "sincronizza la memoria"): show the graph as it is now.
            if (e is HttpException && e.status == 404) {
                Toast.makeText(context, "La nota ha cambiato nome o non c'è più: ho aggiornato il grafo.", Toast.LENGTH_LONG).show()
                selected = null
                scope.launch { c.home.refresh(force = true) }
                return@produceState
            }
            null
        } ?: "Non riesco a leggere la nota."
    }
    val message = when {
        data.oldAgent -> "Aggiorna l'agent sul PC per vedere il grafo."
        connection != ConnectionState.CONNECTED -> "PC non raggiungibile."
        else -> null
    }
    NotesView(data.graph, message, selected, text, onSelect = { selected = it }, onRefresh = { scope.launch { c.home.refresh(force = true) } },
        list = { MemorySection(online = connection == ConnectionState.CONNECTED) })
}
