import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toAwtImage
import androidx.compose.ui.test.*
import androidx.compose.ui.unit.dp
import com.pcc.app.data.ThemeMode
import com.pcc.app.features.smarthome.ChooseSourceStep
import com.pcc.app.features.smarthome.FoundStep
import com.pcc.app.features.smarthome.SmartHomeOverview
import com.pcc.app.features.smarthome.SmartLifeStep
import com.pcc.app.features.smarthome.SmartLifeUi
import com.pcc.app.features.smarthome.SyncResultStep
import com.pcc.app.ui.components.AppBackdrop
import com.pcc.app.ui.components.LocalLiveClocks
import com.pcc.app.ui.theme.PccTheme
import com.pcc.core.smarthome.DiscoveredSmartDevice
import com.pcc.core.smarthome.RemoteButtonInfo
import com.pcc.core.smarthome.SmartAccounts
import com.pcc.core.smarthome.SmartDevice
import com.pcc.core.smarthome.SmartDeviceState
import com.pcc.core.smarthome.SmartLifeAccount
import com.pcc.core.smarthome.SmartSetup
import com.pcc.core.smarthome.SmartSyncResult
import com.pcc.core.smarthome.TapoAccount
import java.io.File
import javax.imageio.ImageIO
import kotlin.test.Test
import kotlin.test.assertEquals

/** Settings → Casa smart: overview and the guided steps. Screenshots go to build/shots (phone size). */
@OptIn(ExperimentalTestApi::class)
class SmartHomeSetupUiTest {
    private val out = File(System.getProperty("shots") ?: "build/shots").apply { mkdirs() }

    private fun ComposeUiTest.shot(name: String) {
        waitForIdle()
        val roots = onAllNodes(isRoot())
        ImageIO.write(roots[roots.fetchSemanticsNodes().size - 1].captureToImage().toAwtImage(), "png", File(out, "$name.png"))
    }

    @Composable
    private fun Phone(content: @Composable () -> Unit) = PccTheme(ThemeMode.DARK, "#8555F2", effects = false) {
        CompositionLocalProvider(LocalLiveClocks provides false) {
            Box(Modifier.size(390.dp, 844.dp)) {
                AppBackdrop()
                Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) { content() }
            }
        }
    }

    private val accounts = SmartAccounts(smartLife = SmartLifeAccount(configured = true, username = "gabry"), tapo = TapoAccount())
    private val devices = listOf(
        SmartDevice("1", "Luce divano", "magichome", room = "Soggiorno", host = "192.168.1.20", state = SmartDeviceState(online = true, on = true)),
        SmartDevice("2", "Telecomando TV", "broadlink", kind = "remote", room = "Soggiorno", host = "192.168.1.21",
            buttons = listOf(RemoteButtonInfo("TV accesa"), RemoteButtonInfo("Volume su")), state = SmartDeviceState(online = true)),
        SmartDevice("3", "Presa stufa", "tapo", kind = "plug", room = "Camera", host = "192.168.1.22", state = SmartDeviceState(online = true, on = false)),
        SmartDevice("4", "Lampada comodino", "tuya", room = "Camera", host = "192.168.1.23", tuyaId = "x", hasLocalKey = true,
            state = SmartDeviceState(online = false, error = "Il dispositivo non risponde")),
    )

    @Test
    fun overviewGroupsByRoomAndExplainsErrors() = runComposeUiTest {
        var added = 0
        setContent { Phone {
            SmartHomeOverview(devices, accounts, refreshing = false, error = null, onAdd = { added++ }, onRefresh = {}, onRetryStates = {},
                onEdit = {}, onRemove = {}, onLearn = {}, onDeleteButton = { _, _ -> }, advancedOpen = false, onToggleAdvanced = {}) {}
        } }
        onNodeWithText("SOGGIORNO").assertExists()
        onNodeWithText("CAMERA").assertExists()
        onNodeWithText("Non risponde", useUnmergedTree = true).assertExists()
        onNodeWithText("via internet", substring = true).assertExists()
        shot("smarthome-1-overview")
        onNodeWithText("Aggiungi dispositivi").performClick()
        assertEquals(1, added)
    }

    @Test
    fun chooseListsEveryApp() = runComposeUiTest {
        var picked: SmartSetup.Source? = null
        setContent { Phone { ChooseSourceStep(accounts, onBack = {}, onPick = { picked = it }) } }
        listOf("Smart Life / Tuya", "TP-Link Tapo", "Broadlink", "Magic Home", "Surplife").forEach { onNodeWithText(it).assertExists() }
        shot("smarthome-2-choose")
        onNodeWithText("Surplife").performClick()
        assertEquals(SmartSetup.Source.SURPLIFE, picked)
    }

    @Test
    fun onePhoneCanSendOrSaveTheQr() = runComposeUiTest {
        var sent = 0
        var saved = 0
        val qr = androidx.compose.ui.graphics.ImageBitmap(64, 64)
        setContent { Phone {
            SmartLifeStep(linked = false, ui = SmartLifeUi(userCode = "eu1a7Kq2", waiting = true, qr = qr, secondsLeft = 272), onBack = {}, onUserCode = {}, onPaste = {},
                onShowQr = {}, onSearch = {}, onAdvanced = {}, forPhone = true, onShareQr = { sent++ }, onSaveQr = { saved++ })
        } }
        onNodeWithText("Invia QR").performScrollTo().performClick()
        onNodeWithText("Salva QR").performScrollTo().performClick()
        assertEquals(1 to 1, sent to saved)
        shot("smarthome-3-smartlife-phone")
    }

    @Test
    fun smartLifeStepsEnableQrAfterCode() = runComposeUiTest {
        var ui by mutableStateOf(SmartLifeUi())
        var qr = 0
        setContent { Phone {
            SmartLifeStep(linked = false, ui = ui, onBack = {}, onUserCode = { ui = ui.copy(userCode = it) }, onPaste = {}, onShowQr = { qr++ }, onSearch = {}, onAdvanced = {})
        } }
        onNodeWithText("Mostra QR").assertIsNotEnabled()
        onNodeWithText("User Code").performTextInput("eu1a7Kq2")
        onNodeWithText("Mostra QR").assertIsEnabled().performClick()
        assertEquals(1, qr)
        ui = ui.copy(waiting = true, shownOnPc = true, secondsLeft = 272)
        onNodeWithText("Scade tra 4:32").assertExists()
        shot("smarthome-3-smartlife")
    }

    @Test
    fun foundStepAddsSelected() = runComposeUiTest {
        val found = listOf(
            DiscoveredSmartDevice("broadlink", "192.168.1.30", name = null, model = "RM4 mini", kind = "remote"),
            DiscoveredSmartDevice("magichome", "192.168.1.31"),
            DiscoveredSmartDevice("magichome", "192.168.1.20", addedAs = "Luce divano"),
            DiscoveredSmartDevice("tuya", "192.168.1.32", tuyaId = "abc", note = "serve la local key (importa dal cloud Tuya)"),
        )
        val list = SmartSetup.candidates(found, devices.map { it.name })
        var selected by mutableStateOf(list.filter { it.addable }.map { it.key }.toSet())
        var adds = 0
        setContent { Phone {
            FoundStep(list, selected, busy = null, onBack = {}, onToggle = { k -> selected = if (k in selected) selected - k else selected + k },
                onAdd = { adds++ }, onSearchAgain = {}, onLink = {})
        } }
        onNodeWithText("Ho trovato 2 dispositivi").assertExists()
        onNodeWithText("Aggiungi i 2 selezionati").assertExists()
        onNodeWithText("Collega Smart Life").assertExists()
        shot("smarthome-4-found")
        onNodeWithText("Telecomando Broadlink").performClick()
        onNodeWithText("Aggiungi 1 dispositivo").performClick()
        assertEquals(1, adds)
    }

    @Test
    fun resultExplainsMissingDevices() = runComposeUiTest {
        val r = SmartSyncResult(added = listOf("Lampadina cucina", "Striscia LED"), notOnLan = listOf("Termostato bagno"), devices = 6)
        setContent { Phone { SyncResultStep(r, onBack = {}, onDone = {}, onSearchAgain = {}) } }
        onNodeWithText("Ho aggiunto 2 dispositivi").assertExists()
        onNodeWithText("Termostato bagno").assertExists()
        shot("smarthome-5-result")
    }
}
