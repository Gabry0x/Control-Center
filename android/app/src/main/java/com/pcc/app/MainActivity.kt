package com.pcc.app

import android.content.Intent
import android.net.Uri
import android.os.Bundle
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.Box
import androidx.compose.material3.ScaffoldDefaults
import androidx.compose.material3.NavigationRailItemDefaults
import androidx.compose.material3.NavigationRailItem
import androidx.compose.material3.NavigationRail
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.Row
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Warning
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.Dashboard
import androidx.compose.material.icons.rounded.Extension
import androidx.compose.material.icons.rounded.Home
import androidx.compose.material.icons.rounded.Settings
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Snackbar
import androidx.compose.material3.SnackbarHost
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.navigation.NavType
import androidx.navigation.navArgument
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontFamily
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavGraph.Companion.findStartDestination
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.currentBackStackEntryAsState
import androidx.navigation.compose.rememberNavController
import com.pcc.app.features.ai.AiScreen
import com.pcc.app.features.builder.ButtonEditorScreen
import com.pcc.app.features.builder.MacrosScreen
import com.pcc.app.features.home.HomeScreen
import com.pcc.app.ui.components.AppBackdrop
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.material3.NavigationBarItemDefaults
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import com.pcc.app.features.plugins.PluginsScreen
import com.pcc.app.features.settings.DiagnosticsScreen
import com.pcc.app.features.settings.GitScreen
import com.pcc.app.features.settings.PairingScreen
import com.pcc.app.features.settings.SettingsScreen
import com.pcc.app.features.workspace.WorkspaceScreen
import com.pcc.app.ui.theme.PccTheme
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.model.RiskLevel
import kotlinx.coroutines.launch

val LocalContainer = staticCompositionLocalOf<AppContainer> { error("No container") }
val LocalSnackbar = staticCompositionLocalOf<SnackbarHostState> { error("No snackbar") }

private data class Tab(val route: String, val label: String, val icon: ImageVector)
private val tabs = listOf(
    Tab("home", "Home", Icons.Rounded.Home), Tab("workspace", "Sezioni", Icons.Rounded.Dashboard),
    Tab("plugins", "Plugin", Icons.Rounded.Extension), Tab("settings", "Impostazioni", Icons.Rounded.Settings),
)

class MainActivity : ComponentActivity() {
    private val pairingLink = mutableStateOf<Uri?>(null)
    private val spotifyCallback = mutableStateOf<Uri?>(null)
    private val jarvisRequest = mutableIntStateOf(0)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        hideNavigationBar()
        handle(intent)
        val container = (application as PccApplication).container
        setContent {
            val settings by container.settings.state.collectAsStateWithLifecycle()
            PccTheme(settings.theme, settings.accent) {
                val snackbar = remember { SnackbarHostState() }
                CompositionLocalProvider(LocalContainer provides container, LocalSnackbar provides snackbar) {
                    Root(snackbar, pairingLink.value, { pairingLink.value = null }, spotifyCallback.value, { spotifyCallback.value = null }, jarvisRequest.intValue)
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); handle(intent) }

    // Full screen: the Android navigation bar is hidden and comes back briefly with a swipe from the edge.
    // The status bar (time, battery) stays, as in the reference design.
    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) hideNavigationBar()
    }

    private fun hideNavigationBar() {
        WindowCompat.getInsetsController(window, window.decorView).apply {
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            hide(WindowInsetsCompat.Type.navigationBars())
        }
    }

    private fun handle(intent: Intent?) {
        if (intent?.action == com.pcc.app.features.jarvis.JarvisWakeService.ACTION_OPEN_JARVIS) {
            jarvisRequest.intValue++
            intent.action = null
            return
        }
        val data = intent?.data?.takeIf { it.scheme == "pcc" } ?: return
        when (data.host) { "pair" -> pairingLink.value = data; "spotify-callback" -> spotifyCallback.value = data }
    }

    override fun onStop() {
        super.onStop()
        val c = (application as PccApplication).container
        c.scope.launch { c.workspace.flush(); c.workspaceStore.backup(c.workspace.current) }
    }
}

@Composable
private fun Root(snackbar: SnackbarHostState, pairingLink: Uri?, onPairingHandled: () -> Unit, spotifyCallback: Uri?, onSpotifyHandled: () -> Unit, jarvisRequest: Int) {
    val nav = rememberNavController()
    val container = LocalContainer.current
    val entry by nav.currentBackStackEntryAsState()
    val route = entry?.destination?.route
    // Return from the Spotify login page: finish the PKCE exchange and report the outcome.
    // Runs in the app scope: clearing the callback recomposes and would cancel a LaunchedEffect mid-exchange.
    LaunchedEffect(spotifyCallback) {
        val uri = spotifyCallback ?: return@LaunchedEffect
        onSpotifyHandled()
        container.scope.launch {
            val message = runCatching { container.spotify.completeLogin(uri.getQueryParameter("code"), uri.getQueryParameter("state"), uri.getQueryParameter("error")) }
                .fold({ "✓ Spotify collegato" }, { "✗ " + (it.message ?: "Collegamento a Spotify non riuscito") })
            snackbar.showSnackbar(message)
        }
    }
    LaunchedEffect(pairingLink) {
        if (pairingLink != null) { nav.navigate("pair?link=" + Uri.encode(pairingLink.toString())); onPairingHandled() }
    }
    LaunchedEffect(jarvisRequest) {
        if (jarvisRequest > 0) nav.navigate("jarvis") { launchSingleTop = true }
    }

    fun openTab(route: String) = nav.navigate(route) { popUpTo(nav.graph.findStartDestination().id) { saveState = true }; launchSingleTop = true; restoreState = true }

    // Landscape phones and tablets: the tabs become a side rail so the content keeps its height.
    val wide = LocalConfiguration.current.screenWidthDp >= 600
    val showTabs = tabs.any { it.route == route }
    Box(Modifier.fillMaxSize()) {
    AppBackdrop()
    Row(Modifier.fillMaxSize()) {
    if (wide && showTabs) NavigationRail(containerColor = MaterialTheme.colorScheme.surfaceContainerLow.copy(alpha = 0.94f)) {
        Spacer(Modifier.weight(1f))
        tabs.forEach { tab ->
            NavigationRailItem(
                selected = route == tab.route, label = { Text(tab.label) }, icon = { Icon(tab.icon, tab.label) },
                onClick = { openTab(tab.route) },
                colors = NavigationRailItemDefaults.colors(
                    selectedIconColor = MaterialTheme.colorScheme.primary, selectedTextColor = MaterialTheme.colorScheme.primary,
                    indicatorColor = MaterialTheme.colorScheme.primary.copy(alpha = 0.16f),
                ),
            )
        }
        Spacer(Modifier.weight(1f))
    }
    Scaffold(
        modifier = Modifier.weight(1f),
        contentWindowInsets = if (wide && showTabs) ScaffoldDefaults.contentWindowInsets.only(WindowInsetsSides.Vertical + WindowInsetsSides.End) else ScaffoldDefaults.contentWindowInsets,
        containerColor = Color.Transparent,
        contentColor = MaterialTheme.colorScheme.onBackground,
        snackbarHost = {
            SnackbarHost(snackbar) { data ->
                Snackbar(data, containerColor = MaterialTheme.colorScheme.surfaceContainerHighest, contentColor = MaterialTheme.colorScheme.onSurface,
                    actionColor = MaterialTheme.colorScheme.primary, shape = RoundedCornerShape(Tokens.radiusS))
            }
        },
        bottomBar = {
            if (!wide && showTabs) NavigationBar(containerColor = MaterialTheme.colorScheme.surfaceContainerLow.copy(alpha = 0.94f), tonalElevation = 0.dp) {
                tabs.forEach { tab ->
                    NavigationBarItem(
                        selected = route == tab.route, label = { Text(tab.label) }, icon = { Icon(tab.icon, tab.label) },
                        onClick = { openTab(tab.route) },
                        colors = NavigationBarItemDefaults.colors(
                            selectedIconColor = MaterialTheme.colorScheme.primary, selectedTextColor = MaterialTheme.colorScheme.primary,
                            indicatorColor = MaterialTheme.colorScheme.primary.copy(alpha = 0.16f),
                        ),
                    )
                }
            }
        },
    ) { padding ->
        NavHost(
            nav, startDestination = "home", modifier = Modifier.padding(padding),
            enterTransition = { fadeIn(tween(220)) + slideInVertically(tween(220)) { it / 40 } },
            exitTransition = { fadeOut(tween(140)) },
            popEnterTransition = { fadeIn(tween(220)) },
            popExitTransition = { fadeOut(tween(140)) + slideOutVertically(tween(180)) { it / 40 } },
        ) {
            composable("home") {
                HomeScreen(onOpenAi = { nav.navigate("jarvis") }, onPair = { nav.navigate("pair") }, onSettings = { openTab("settings") },
                    onOpenSection = { id -> container.sectionRequest.value = id; openTab("workspace") }, onOpenMacros = { nav.navigate("macros") })
            }
            composable("workspace") { WorkspaceScreen(onEditButton = { s, b -> nav.navigate("editor/$s?button=${b ?: ""}") }, onMacros = { nav.navigate("macros") }) }
            composable("editor/{section}?button={button}", arguments = listOf(navArgument("button") { type = NavType.StringType; nullable = true; defaultValue = null })) { e ->
                ButtonEditorScreen(e.arguments?.getString("section")!!, e.arguments?.getString("button")?.ifBlank { null }) { nav.popBackStack() }
            }
            composable("macros") { MacrosScreen { nav.popBackStack() } }
            composable("ai") { AiScreen() }
            composable("jarvis") { com.pcc.app.features.jarvis.JarvisScreen(onBack = { nav.popBackStack() }) }
            composable("plugins") { PluginsScreen() }
            composable("settings") { SettingsScreen(onPair = { nav.navigate("pair") }, onDiagnostics = { nav.navigate("diagnostics") }, onGit = { nav.navigate("git") }) }
            composable("pair?link={link}", arguments = listOf(navArgument("link") { type = NavType.StringType; nullable = true; defaultValue = null })) { e -> PairingScreen(e.arguments?.getString("link")) { nav.popBackStack() } }
            composable("diagnostics") { DiagnosticsScreen { nav.popBackStack() } }
            composable("git") { GitScreen { nav.popBackStack() } }
        }
    }
    }
    }
    ConfirmationDialog()
    com.pcc.app.features.jarvis.JarvisConfirmDialog()
}

/** Every confirmation requested by the Action Engine (user, macro or AI) is shown here. */
@Composable
private fun ConfirmationDialog() {
    val container = LocalContainer.current
    val pending by container.pending.collectAsStateWithLifecycle()
    val p = pending ?: return
    val critical = p.request.risk == RiskLevel.CRITICAL
    AlertDialog(
        onDismissRequest = { p.answer.complete(false) },
        icon = { Icon(Icons.Filled.Warning, null, tint = if (critical) Tokens.danger else Tokens.warn) },
        title = { Text(p.request.title) },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                Text(p.request.message)
                p.request.preview?.let { Text("\n" + it, fontFamily = FontFamily.Monospace, style = MaterialTheme.typography.bodyMedium) }
            }
        },
        confirmButton = { TextButton(onClick = { p.answer.complete(true) }) { Text(if (critical) "Yes, continue" else "Confirm", color = if (critical) Tokens.danger else MaterialTheme.colorScheme.primary) } },
        dismissButton = { TextButton(onClick = { p.answer.complete(false) }) { Text("Cancel") } },
    )
}
