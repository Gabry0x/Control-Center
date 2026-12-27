package com.pcc.app.features.home

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.repeatOnLifecycle
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.ui.components.PcOffBanner
import com.pcc.app.net.ConnectionState
import com.pcc.core.model.Actions
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * With the Linux server: asks every 15 seconds, while the screen is visible, whether the main PC is on, and shows
 * the banner while it is off. With the PC's own agent the question has no answer and nothing changes.
 */
@Composable
internal fun MainPcBanner() {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    val connection by c.events.state.collectAsStateWithLifecycle()
    val off by c.pcOff.collectAsStateWithLifecycle()
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(connection) {
        if (connection != ConnectionState.CONNECTED) return@LaunchedEffect
        lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
            while (true) { c.refreshMainPc(); delay(15_000L) }
        }
    }
    if (off != null) PcOffBanner {
        scope.launch {
            val r = c.engine.execute(Actions.of("pc.wake", "Accendi il PC"))
            snackbar.showSnackbar(r.message.ifBlank { "Segnale di accensione mandato" })
        }
    }
}
