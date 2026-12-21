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
import androidx.lifecycle.repeatOnLifecycle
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
import com.pcc.app.ui.components.HudTopBar
import androidx.compose.foundation.layout.statusBarsPadding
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
import com.pcc.app.ui.theme.HudType
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontWeight
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.model.RiskLevel
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.launch

val LocalContainer = staticCompositionLocalOf<AppContainer> { error("No container") }
val LocalSnackbar = staticCompositionLocalOf<SnackbarHostState> { error("No snackbar") }

private data class Tab(val route: String, val label: String, val icon: ImageVector)
private val hudTabs get() = tabs.map { com.pcc.app.ui.components.HudTab(it.route, it.label, it.icon) }
private val tabs = listOf(
    Tab("home", "Home", Icons.Rounded.Home), Tab("workspace", "Sezioni", Icons.Rounded.Dashboard),
    // Aurora OS: the command center and, as they arrive, the other modules. Plugins moved into Settings → Strumenti.
    Tab("auroraos", "Aurora OS", Icons.Rounded.AutoAwesome), Tab("settings", "Impostazioni", Icons.Rounded.Settings),
)

class MainActivity : ComponentActivity() {
    private val pairingLink = mutableStateOf<Uri?>(null)
    private val spotifyCallback = mutableStateOf<Uri?>(null)
    private lateinit var screenAwake: ScreenAwake

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        HudType.family = FontFamily(
            Font(R.font.chakra_petch_medium, FontWeight.Medium),
            Font(R.font.chakra_petch_semibold, FontWeight.SemiBold),
            Font(R.font.chakra_petch_bold, FontWeight.Bold),
        )
        enableEdgeToEdge()
        hideNavigationBar()
        handle(intent)
        val container = (application as PccApplication).container
        // Schermo sempre acceso: follows the setting, and Aurora's wake phrase brightens the screen again.
        screenAwake = ScreenAwake(window)
        lifecycleScope.launch {
            container.settings.state.collect { screenAwake.configure(it.keepScreenOn, it.dimAfterSeconds) }
        }
        lifecycleScope.launch { container.jarvis.wakeEvents.collect { screenAwake.wake() } }
        setContent {
            val settings by container.settings.state.collectAsStateWithLifecycle()
            PccTheme(settings.theme, settings.accent, effects = settings.hudEffects) {
                val snackbar = remember { SnackbarHostState() }
                CompositionLocalProvider(LocalContainer provides container, LocalSnackbar provides snackbar) {
                    Root(snackbar, pairingLink.value, { pairingLink.value = null }, spotifyCallback.value, { spotifyCallback.value = null })
                }
            }
        }
    }

    override fun dispatchTouchEvent(ev: android.view.MotionEvent): Boolean =
        if (::screenAwake.isInitialized && screenAwake.onTouch(ev)) true else super.dispatchTouchEvent(ev)

    override fun dispatchKeyEvent(event: android.view.KeyEvent): Boolean {
        if (::screenAwake.isInitialized) screenAwake.wake()
        return super.dispatchKeyEvent(event)
    }

    override fun onResume() { super.onResume(); screenAwake.onVisible(true) }
    override fun onPause() { super.onPause(); screenAwake.onVisible(false) }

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
        val data = intent?.data?.takeIf { it.scheme == "pcc" } ?: return
        when (data.host) { "pair" -> pairingLink.value = data; "spotify-callback" -> spotifyCallback.value = data }
    }

    // Aurora: microphone (and, on Android 13+, the notification of the listening service) asked once, at the first start.
    private val auroraPermissions = registerForActivityResult(androidx.activity.result.contract.ActivityResultContracts.RequestMultiplePermissions()) { granted ->
        val jarvis = (application as PccApplication).container.jarvis
        if (granted[android.Manifest.permission.RECORD_AUDIO] == true) jarvis.setWakeWord(jarvis.wakeWord.value)
    }

    override fun onStart() {
        super.onStart()
        val jarvis = (application as PccApplication).container.jarvis
        jarvis.setForeground(true)
        val micGranted = jarvis.hasMicPermission()
        if (jarvis.wakeWord.value && !micGranted && !jarvis.askedMicPermission()) {
            jarvis.markMicPermissionAsked()
            auroraPermissions.launch(buildList {
                add(android.Manifest.permission.RECORD_AUDIO)
                if (android.os.Build.VERSION.SDK_INT >= 33) add(android.Manifest.permission.POST_NOTIFICATIONS)
            }.toTypedArray())
        }
        // The listening service can only start while the app is visible: (re)started at every opening.
        com.pcc.app.features.jarvis.AuroraListenService.sync(this, jarvis.wakeCanRun() && micGranted)
    }

    override fun onStop() {
        super.onStop()
        val c = (application as PccApplication).container
        c.jarvis.setForeground(false)
        c.scope.launch { c.workspace.flush(); c.workspaceStore.backup(c.workspace.current) }
    }
}

@Composable
private fun Root(snackbar: SnackbarHostState, pairingLink: Uri?, onPairingHandled: () -> Unit, spotifyCallback: Uri?, onSpotifyHandled: () -> Unit) {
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
    // "Aurora, svegliati" heard anywhere in the app: open Aurora's screen.
    LaunchedEffect(Unit) {
        container.jarvis.wakeEvents.collect { if (nav.currentDestination?.route != "jarvis") nav.navigate("jarvis") { launchSingleTop = true } }
    }
    LaunchedEffect(pairingLink) {
        if (pairingLink != null) { nav.navigate("pair?link=" + Uri.encode(pairingLink.toString())); onPairingHandled() }
    }

    fun openTab(route: String) = nav.navigate(route) { popUpTo(nav.graph.findStartDestination().id) { saveState = true }; launchSingleTop = true; restoreState = true }

    // Landscape phones and small tablets: the tabs become a side rail so the content keeps its height.
    // Large tablets: a HUD top bar (app name and PC link, tabs, date and status) leaves the whole width to the dashboard.
    val widthDp = LocalConfiguration.current.screenWidthDp
    val hudBar = widthDp >= 960
    val wide = widthDp >= 600 && !hudBar
    val showTabs = tabs.any { it.route == route }
    val settingsState by container.settings.state.collectAsStateWithLifecycle()
    val connection by container.events.state.collectAsStateWithLifecycle()
    val connectionRoute by container.route.collectAsStateWithLifecycle()
    Box(Modifier.fillMaxSize()) {
    AppBackdrop()
    Row(Modifier.fillMaxSize()) {
    if (wide && showTabs) NavigationRail(containerColor = MaterialTheme.colorScheme.surfaceContainerLow.copy(alpha = 0.82f)) {
        Spacer(Modifier.weight(1f))
        tabs.forEach { tab ->
            NavigationRailItem(
                selected = route == tab.route, label = { Text(tab.label) }, icon = { Icon(tab.icon, tab.label) },
                onClick = { openTab(tab.route) },
                colors = NavigationRailItemDefaults.colors(
                    selectedIconColor = MaterialTheme.colorScheme.primary, selectedTextColor = MaterialTheme.colorScheme.primary,
                    indicatorColor = MaterialTheme.colorScheme.primary.copy(alpha = 0.28f),
                ),
            )
        }
        Spacer(Modifier.weight(1f))
    }
    Scaffold(
        modifier = Modifier.weight(1f),
        topBar = {
            if (hudBar && showTabs) {
                val pc = settingsState.activePc
                val (status, color) = when {
                    pc == null -> "nessun PC" to Tokens.muted
                    connection == com.pcc.app.net.ConnectionState.CONNECTED && connectionRoute == ConnectionRoute.AWAY -> "da remoto" to Tokens.cyan
                    connection == com.pcc.app.net.ConnectionState.CONNECTED -> "online" to Tokens.ok
                    connection == com.pcc.app.net.ConnectionState.CONNECTING -> "connessione…" to Tokens.warn
                    else -> "offline" to Tokens.danger
                }
                // Weather next to the clock: refreshed when the bar is visible, at most every 30 minutes or when the place changes.
                val place = settingsState.location
                val lifecycle = androidx.lifecycle.compose.LocalLifecycleOwner.current.lifecycle
                androidx.compose.runtime.LaunchedEffect(place?.countryCode, place?.latitude, place?.longitude, settingsState.manualCountry) {
                    lifecycle.repeatOnLifecycle(androidx.lifecycle.Lifecycle.State.RESUMED) {
                        while (true) { container.weather.refresh(); kotlinx.coroutines.delay(10 * 60_000L) }
                    }
                }
                HudTopBar(hudTabs, route, ::openTab, pc?.name, status, color, Modifier.statusBarsPadding(), weather = settingsState.weather)
            }
        },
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
            if (!wide && !hudBar && showTabs) NavigationBar(containerColor = MaterialTheme.colorScheme.surfaceContainerLow.copy(alpha = 0.88f), tonalElevation = 0.dp) {
                tabs.forEach { tab ->
                    NavigationBarItem(
                        selected = route == tab.route, label = { Text(tab.label) }, icon = { Icon(tab.icon, tab.label) },
                        onClick = { openTab(tab.route) },
                        colors = NavigationBarItemDefaults.colors(
                            selectedIconColor = MaterialTheme.colorScheme.primary, selectedTextColor = MaterialTheme.colorScheme.primary,
                            indicatorColor = MaterialTheme.colorScheme.primary.copy(alpha = 0.28f),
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
                HomeScreen(onPair = { nav.navigate("pair") }, onSettings = { openTab("settings") },
                    onOpenSection = { id -> container.sectionRequest.value = id; openTab("workspace") }, onOpenMacros = { nav.navigate("macros") },
                    onSmartHome = { nav.navigate("smarthome") }, onJarvis = { nav.navigate("jarvis") })
            }
            composable("workspace") { WorkspaceScreen(onEditButton = { s, b -> nav.navigate("editor/$s?button=${b ?: ""}") }, onMacros = { nav.navigate("macros") }) }
            composable("editor/{section}?button={button}", arguments = listOf(navArgument("button") { type = NavType.StringType; nullable = true; defaultValue = null })) { e ->
                ButtonEditorScreen(e.arguments?.getString("section")!!, e.arguments?.getString("button")?.ifBlank { null }) { nav.popBackStack() }
            }
            composable("macros") { MacrosScreen { nav.popBackStack() } }
            composable("ai") { AiScreen() }
            composable("jarvis") { com.pcc.app.features.jarvis.JarvisScreen(onBack = { nav.popBackStack() }, onSettings = { nav.navigate("aurora-settings") }) }
            composable("auroraos") { com.pcc.app.features.auroraos.AuroraOsScreen() }
            composable("plugins") { PluginsScreen(onBack = { nav.popBackStack() }) }
            composable("settings") { SettingsScreen(onPair = { nav.navigate("pair") }, onDiagnostics = { nav.navigate("diagnostics") }, onGit = { nav.navigate("git") }, onSmartHome = { nav.navigate("smarthome") }, onJarvis = { nav.navigate("jarvis") },
                onPlugins = { nav.navigate("plugins") }) }
            // Aurora's gear: the same Settings, opened on Aurora → Cervello; its back arrow returns to Aurora.
            composable("aurora-settings") {
                SettingsScreen(onPair = { nav.navigate("pair") }, onDiagnostics = { nav.navigate("diagnostics") }, onGit = { nav.navigate("git") },
                    onSmartHome = { nav.navigate("smarthome") }, onPlugins = { nav.navigate("plugins") }, start = com.pcc.app.features.settings.SettingsPage.BRAIN, onClose = { nav.popBackStack() })
            }
            composable("pair?link={link}", arguments = listOf(navArgument("link") { type = NavType.StringType; nullable = true; defaultValue = null })) { e -> PairingScreen(e.arguments?.getString("link")) { nav.popBackStack() } }
            composable("diagnostics") { DiagnosticsScreen { nav.popBackStack() } }
            composable("git") { GitScreen { nav.popBackStack() } }
            composable("smarthome") { com.pcc.app.features.smarthome.SmartHomeScreen { nav.popBackStack() } }
        }
    }
    }
    }
    ConfirmationDialog()
    com.pcc.app.features.jarvis.JarvisConfirmDialog()
    com.pcc.app.features.settings.AppUpdateDialog()
    com.pcc.app.features.settings.ProfileImportedDialog()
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
