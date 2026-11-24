package com.pcc.app.features.settings

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.LocalContainer
import com.pcc.app.LocalSnackbar
import com.pcc.app.data.SecretStore
import com.pcc.app.net.AgentHttp
import com.pcc.app.net.OkHttpTransport
import com.pcc.core.ai.AiSettings
import com.pcc.core.ai.ModelCatalog
import com.pcc.core.ai.ModelInfo
import kotlinx.coroutines.launch

/**
 * "Load available models": asks the provider which models this key can use and lets the user pick one, so a
 * retired or misspelled id (HTTP 404) is never typed by hand. [typedKey] is a key entered but not saved yet.
 */
@Composable
internal fun ModelPicker(settings: AiSettings, typedKey: String?, onPick: (String) -> Unit) {
    val c = LocalContainer.current
    val snackbar = LocalSnackbar.current
    val scope = rememberCoroutineScope()
    var loading by remember { mutableStateOf(false) }
    var models by remember { mutableStateOf<List<ModelInfo>?>(null) }
    var filter by remember { mutableStateOf("") }

    Row(verticalAlignment = Alignment.CenterVertically) {
        OutlinedButton(enabled = !loading, onClick = {
            loading = true
            scope.launch {
                runCatching {
                    val key = typedKey ?: c.secrets.get(SecretStore.aiKey(settings.provider.name))
                    ModelCatalog.list(settings, key, OkHttpTransport(AgentHttp.public))
                }.onSuccess { list ->
                    if (list.isEmpty()) snackbar.showSnackbar("The provider returned no models") else { filter = ""; models = list }
                }.onFailure { snackbar.showSnackbar(it.message ?: "Could not load the models") }
                loading = false
            }
        }) { Text("Load available models") }
        if (loading) { Spacer(Modifier.width(12.dp)); CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp) }
    }

    val list = models ?: return
    AlertDialog(
        onDismissRequest = { models = null },
        title = { Text("Choose a model") },
        text = {
            Column {
                OutlinedTextField(filter, { filter = it }, label = { Text("Search") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                Spacer(Modifier.width(8.dp))
                val shown = list.filter { filter.isBlank() || it.id.contains(filter, true) || it.displayName.contains(filter, true) }
                LazyColumn(Modifier.heightIn(max = 380.dp)) {
                    items(shown, key = { it.id }) { m ->
                        Column(Modifier.fillMaxWidth().clickable { models = null; onPick(m.id) }.padding(vertical = 10.dp)) {
                            Text(m.displayName, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            if (m.displayName != m.id) Text(m.id, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }
        },
        confirmButton = { TextButton(onClick = { models = null }) { Text("Close") } },
    )
}
