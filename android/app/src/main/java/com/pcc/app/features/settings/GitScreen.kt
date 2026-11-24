package com.pcc.app.features.settings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.unit.dp
import com.pcc.app.LocalContainer
import com.pcc.app.ui.components.PccCard
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.model.Actions
import kotlinx.coroutines.launch

/**
 * Repository management through the agent's Git module (status, history, branches, commit, tag, pull, push).
 * Write operations ask for confirmation; push additionally requires allowPush in the module settings.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun GitScreen(onBack: () -> Unit) {
    val c = LocalContainer.current
    val scope = rememberCoroutineScope()
    var output by remember { mutableStateOf("") }
    var message by remember { mutableStateOf("") }
    var branch by remember { mutableStateOf("") }
    var version by remember { mutableStateOf("") }
    fun run(type: String, vararg p: Pair<String, Any?>) = scope.launch { output = c.engine.execute(Actions.of(type, null, *p)).let { "${it.status.name.lowercase()}: ${it.message}" } }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(Tokens.pad), verticalArrangement = Arrangement.spacedBy(Tokens.gap)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Back") }
            Text("Git & GitHub", style = MaterialTheme.typography.titleLarge)
        }
        Text("Set the repository folder in Plugins → Git & GitHub → Configure. Authentication uses GitHub CLI / Git Credential Manager on the PC; no token is stored in the app.",
            style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = { run("git.status") }) { Text("Status") }
            OutlinedButton(onClick = { run("git.log", "limit" to 30) }) { Text("History") }
            OutlinedButton(onClick = { run("git.branches") }) { Text("Branches") }
            OutlinedButton(onClick = { run("git.diff_stat") }) { Text("Changes") }
            OutlinedButton(onClick = { run("git.pull") }) { Text("Pull") }
        }
        PccCard {
            OutlinedTextField(message, { message = it }, label = { Text("Commit message") }, modifier = Modifier.fillMaxWidth())
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Button(enabled = message.isNotBlank(), onClick = { run("git.commit", "message" to message.trim()) }) { Text("Commit all") }
                OutlinedButton(onClick = { run("git.push", "includeTags" to true) }) { Text("Push") }
            }
        }
        PccCard {
            OutlinedTextField(branch, { branch = it.trim() }, label = { Text("Branch") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedButton(enabled = branch.isNotBlank(), onClick = { run("git.create_branch", "name" to branch) }) { Text("Create") }
                OutlinedButton(enabled = branch.isNotBlank(), onClick = { run("git.checkout", "branch" to branch) }) { Text("Switch") }
            }
        }
        PccCard {
            OutlinedTextField(version, { version = it.trim() }, label = { Text("Release version (e.g. 1.2.0)") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            OutlinedButton(enabled = version.isNotBlank(), onClick = { run("git.tag_release", "version" to version) }) { Text("Create tag") }
            Text("Pushing a v* tag starts the GitHub release workflow (APK + Windows installer).", style = MaterialTheme.typography.labelSmall, color = Tokens.muted)
        }
        if (output.isNotBlank()) PccCard { Text(output, fontFamily = FontFamily.Monospace, style = MaterialTheme.typography.labelSmall) }
    }
}
