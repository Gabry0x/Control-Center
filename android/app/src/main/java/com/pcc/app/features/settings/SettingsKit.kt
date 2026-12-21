package com.pcc.app.features.settings

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.automirrored.rounded.KeyboardArrowRight
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.KeyboardArrowDown
import androidx.compose.material.icons.rounded.KeyboardArrowUp
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material3.Button
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.app.ui.components.GlassCard
import com.pcc.app.ui.components.StatusPill
import com.pcc.app.ui.theme.Tokens
import java.text.Normalizer

/*
 * Building blocks of Settings (2.11.2): one page for the app and Aurora, a search field, groups of rows, base settings
 * in view and technical ones behind "Mostra le impostazioni avanzate". Android-free (only Compose), so the ui-tests
 * module renders the same code for screenshots.
 */

/** The pages of Settings. [group] is the heading the page sits under on the main list. */
enum class SettingsPage(val title: String, val group: String, val subtitle: String) {
    HOME("Impostazioni", "", "Tutto in un posto. Le modifiche si salvano da sole."),
    ACCOUNTS("Account e collegamenti", "Collegamenti", "Ogni servizio, il suo stato e cosa fare"),
    BRAIN("Cervello", "Aurora", "Quale AI risponde e come"),
    VOICE("Voce e ascolto", "Aurora", "Come parla, quando ti ascolta e le tue frasi"),
    PERMISSIONS("Cosa può fare", "Aurora", "Quanto Aurora e l'AI possono agire da sole"),
    MEMORY("Memoria", "Aurora", "Cosa ricorda di te"),
    APPEARANCE("Aspetto", "App", "Tema, colori, animazioni e schermo"),
    BACKUP("Home e backup", "App", "Sezioni, pulsanti e macro"),
    NOTIFICATIONS("Notifiche", "App", "Promemoria, briefing, email e appuntamenti sul telefono"),
    NEW_DEVICE("Nuovo telefono o tablet", "App", "Copia tutto con un QR"),
    UPDATES("Aggiornamenti", "App", "Scaricati dal PC");

    val mono: String get() = title.take(1)
}

/** Screens of their own, opened from the "Strumenti" group. */
enum class SettingsTool(val title: String, val subtitle: String) {
    SMART_HOME("Casa smart", "Luci, prese, telecomandi"),
    PLUGINS("Moduli e plugin", "Moduli del PC, permessi, importa"),
    DIAGNOSTICS("Diagnostica e log", "Se qualcosa non va"),
    GIT("Git e GitHub", "Repository del progetto"),
}

/** One searchable setting: where it lives and the words that find it. */
data class SettingsEntry(
    val label: String,
    val page: SettingsPage? = null,
    val tool: SettingsTool? = null,
    val keywords: String = "",
    val advanced: Boolean = false,
) {
    /** "Aurora › Cervello · avanzate": where the result opens. */
    val path: String get() = when {
        tool != null -> "Strumenti"
        page != null -> page.group + " › " + page.title + if (advanced) " · avanzate" else ""
        else -> ""
    }
}

/** Every setting, for the search field. Keep in step with the pages (SettingsPages.kt, AuroraSettings.kt). */
object SettingsCatalog {
    private fun e(page: SettingsPage, label: String, keywords: String = "", advanced: Boolean = false) = SettingsEntry(label, page, null, keywords, advanced)

    val entries: List<SettingsEntry> = listOf(
        e(SettingsPage.ACCOUNTS, "PC collegati", "computer agent pair associa usa dimentica certificato indirizzo"),
        e(SettingsPage.ACCOUNTS, "Collega un altro PC", "pair associa nuovo pc codice qr"),
        e(SettingsPage.ACCOUNTS, "ChatGPT", "openai codex abbonamento piano login accedi esci account"),
        e(SettingsPage.ACCOUNTS, "Google", "gmail calendar calendario email posta oauth client id secret account"),
        e(SettingsPage.ACCOUNTS, "Spotify", "musica volume premium client id redirect account"),
        e(SettingsPage.ACCOUNTS, "Smart Life e Tapo", "casa smart tuya tp-link luci prese account"),
        e(SettingsPage.ACCOUNTS, "Accesso da fuori casa", "tailscale remoto 4g 5g fuori casa vpn"),
        e(SettingsPage.ACCOUNTS, "Aggiornamento dati del PC", "intervallo monitoraggio secondi cpu ram", advanced = true),
        e(SettingsPage.BRAIN, "Ordine dei motori", "chatgpt gemini freellmapi cascata riserva motore ai"),
        e(SettingsPage.BRAIN, "Usa ChatGPT per primo", "chatgpt primo abbonamento"),
        e(SettingsPage.BRAIN, "Motore AI", "gemini freellmapi openai compatibile provider servizio"),
        e(SettingsPage.BRAIN, "Chiave API", "key chiave gemini aistudio freellmapi openai salva rimuovi"),
        e(SettingsPage.BRAIN, "Stile di risposta", "rapida equilibrata accurata veloce ragionamento"),
        e(SettingsPage.BRAIN, "Sceglie il modello da sola", "modello rapido difficile automatico"),
        e(SettingsPage.BRAIN, "Comandi comuni senza AI", "luci volume app musica locale subito"),
        e(SettingsPage.BRAIN, "Riserva quando Gemini non risponde", "backup freellmapi openai limite esaurito"),
        e(SettingsPage.BRAIN, "Proteggi i dati sensibili", "privacy iban password pin documenti salute sensibili"),
        e(SettingsPage.BRAIN, "Modello", "model gemini-flash fallback riserva elenco", advanced = true),
        e(SettingsPage.BRAIN, "Ragionamento e tempo massimo", "reasoning effort timeout secondi", advanced = true),
        e(SettingsPage.BRAIN, "Riserva in parallelo", "parallelo hedge veloce", advanced = true),
        e(SettingsPage.BRAIN, "Indirizzo FreeLLMAPI", "url endpoint server 31415", advanced = true),
        e(SettingsPage.BRAIN, "Prova connessione", "test verifica motori", advanced = true),
        e(SettingsPage.BRAIN, "Chat AI dell'app", "scheda ai provider endpoint token telefono", advanced = true),
        e(SettingsPage.VOICE, "Voce di Aurora", "elsa isabella microsoft edge-tts voce telefono ascolta"),
        e(SettingsPage.VOICE, "Leggi le risposte ad alta voce", "parla audio volume"),
        e(SettingsPage.VOICE, "«Aurora, svegliati»", "wake parola ascolto microfono offline"),
        e(SettingsPage.VOICE, "Frasi tue", "buonanotte comandi personali frase spegni pc macro scorciatoia senza ai"),
        e(SettingsPage.PERMISSIONS, "Aurora attiva", "accendi spegni disattiva"),
        e(SettingsPage.PERMISSIONS, "Livello di permessi", "conferma chiede prima azioni sicure solo guardare analisi"),
        e(SettingsPage.PERMISSIONS, "AI sul PC", "blocca consenti sola lettura pc"),
        e(SettingsPage.PERMISSIONS, "Categorie consentite", "categorie applicazioni audio file web macro plugin git", advanced = true),
        e(SettingsPage.PERMISSIONS, "Revoca tutti i permessi", "revoca blocca"),
        e(SettingsPage.MEMORY, "Cartella della memoria", "appunti note google drive onedrive cartella"),
        e(SettingsPage.MEMORY, "Cancella le preferenze ricordate", "dimentica cancella memoria"),
        e(SettingsPage.APPEARANCE, "Tema", "scuro chiaro sistema dark light"),
        e(SettingsPage.APPEARANCE, "Colore principale", "accento colore viola"),
        e(SettingsPage.APPEARANCE, "Animazioni", "effetti hud movimento"),
        e(SettingsPage.APPEARANCE, "Schermo sempre acceso", "stand-by standby blocco spegnimento display sveglio luminosità"),
        e(SettingsPage.APPEARANCE, "Abbassa la luminosità dopo", "inattività tempo minimo schermo"),
        e(SettingsPage.BACKUP, "Esporta e importa", "workspace backup sposta"),
        e(SettingsPage.BACKUP, "Ripristina un backup", "backup ripristina"),
        e(SettingsPage.BACKUP, "Torna alla Home predefinita", "reset azzera"),
        e(SettingsPage.NOTIFICATIONS, "Collega Firebase", "notifiche push firebase google-services account di servizio"),
        e(SettingsPage.NOTIFICATIONS, "Quali notifiche", "promemoria timer briefing buongiorno ricerca email posta calendario appuntamenti domande"),
        e(SettingsPage.NOTIFICATIONS, "Orario di silenzio", "non disturbare notte silenzio"),
        e(SettingsPage.NOTIFICATIONS, "Invia una prova", "test notifica prova"),
        e(SettingsPage.NEW_DEVICE, "Mostra il QR", "nuovo telefono tablet copia trasferisci"),
        e(SettingsPage.UPDATES, "Controlla aggiornamenti", "versione aggiorna release apk agent"),
        SettingsEntry("Casa smart", tool = SettingsTool.SMART_HOME, keywords = "dispositivi luci prese telecomandi stanze aggiungi"),
        SettingsEntry("Moduli e plugin", tool = SettingsTool.PLUGINS, keywords = "plugin moduli permessi importa abilita disattiva"),
        SettingsEntry("Diagnostica e log", tool = SettingsTool.DIAGNOSTICS, keywords = "log errori problemi"),
        SettingsEntry("Git e GitHub", tool = SettingsTool.GIT, keywords = "repository commit"),
    )

    /** Lower case, no accents: "Perché" and "perche" match. */
    fun normalize(s: String): String =
        Normalizer.normalize(s.lowercase(), Normalizer.Form.NFD).replace(Regex("\\p{Mn}+"), "").replace(Regex("[«»]"), "").trim()

    /** Every word of [query] must appear in the label, the keywords or the page's name. Labels that match come first. */
    fun search(query: String): List<SettingsEntry> {
        val words = normalize(query).split(Regex("\\s+")).filter { it.isNotEmpty() }
        if (words.isEmpty()) return emptyList()
        return entries.filter { en ->
            val hay = normalize(listOf(en.label, en.keywords, en.page?.title.orEmpty(), en.tool?.title.orEmpty()).joinToString(" "))
            words.all { it in hay }
        }.sortedBy { en -> if (words.all { it in normalize(en.label) }) 0 else 1 }
    }
}

/** Colour of a status pill. */
enum class Tone { OK, WARN, ERROR, OFF, INFO }

fun Tone.color(): Color = when (this) {
    Tone.OK -> Tokens.ok
    Tone.WARN -> Tokens.warn
    Tone.ERROR -> Tokens.danger
    Tone.OFF -> Tokens.muted
    Tone.INFO -> Tokens.cyan
}

/** What a service row shows on the right: e.g. "Collegato" in green. */
data class SettingStatus(val text: String, val tone: Tone)

/** Kind of a group: advanced groups have a violet heading, the danger zone a red one. */
enum class SectionKind { NORMAL, ADVANCED, DANGER }

/** Page title, its one-line description and, on a phone, the back arrow. */
@Composable
fun SettingsHeader(title: String, subtitle: String, onBack: (() -> Unit)?, trailing: @Composable () -> Unit = {}) {
    Row(Modifier.fillMaxWidth().padding(top = 8.dp, bottom = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        if (onBack != null) IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Indietro") }
        Column(Modifier.weight(1f).padding(start = if (onBack != null) 0.dp else 4.dp)) {
            Text(title, style = MaterialTheme.typography.headlineSmall, maxLines = 2, overflow = TextOverflow.Ellipsis)
            if (subtitle.isNotEmpty()) Text(subtitle, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        trailing()
    }
}

@Composable
fun SettingsSearchField(query: String, onQuery: (String) -> Unit, modifier: Modifier = Modifier) {
    OutlinedTextField(
        query, onQuery, modifier.fillMaxWidth(), singleLine = true, shape = RoundedCornerShape(Tokens.radiusM),
        placeholder = { Text("Cerca: voce, Spotify, chiave…") },
        leadingIcon = { Icon(Icons.Rounded.Search, null) },
        trailingIcon = { if (query.isNotEmpty()) IconButton(onClick = { onQuery("") }) { Icon(Icons.Rounded.Close, "Cancella la ricerca") } },
    )
}

/** A group: small heading and a card holding its rows, separated by thin lines. */
@Composable
fun SettingsSection(title: String, kind: SectionKind = SectionKind.NORMAL, content: @Composable ColumnScope.() -> Unit) {
    Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        if (title.isNotEmpty()) Text(
            title.uppercase(), Modifier.padding(horizontal = 4.dp),
            style = MaterialTheme.typography.labelMedium.copy(letterSpacing = 1.2.sp, fontWeight = FontWeight.SemiBold),
            color = when (kind) { SectionKind.NORMAL -> MaterialTheme.colorScheme.onSurfaceVariant; SectionKind.ADVANCED -> Tokens.violetLight; SectionKind.DANGER -> Tokens.danger },
        )
        GlassCard(Modifier.fillMaxWidth(), contentPadding = PaddingValues(0.dp), accent = if (kind == SectionKind.DANGER) Tokens.danger else null, content = content)
    }
}

/** Thin line between two rows of a group. */
@Composable
fun RowDivider() = HorizontalDivider(Modifier.padding(horizontal = 14.dp), color = MaterialTheme.colorScheme.outlineVariant)

@Composable
private fun Mono(text: String, filled: Boolean = false) {
    Box(
        Modifier.size(36.dp).clip(RoundedCornerShape(11.dp))
            .background(if (filled) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.surfaceContainerHigh),
        contentAlignment = Alignment.Center,
    ) {
        Text(text, style = MaterialTheme.typography.titleSmall, color = if (filled) MaterialTheme.colorScheme.onPrimary else Tokens.violetLight)
    }
}

@Composable
private fun Labels(title: String, subtitle: String?, modifier: Modifier) {
    Column(modifier, verticalArrangement = Arrangement.spacedBy(2.dp)) {
        Text(title, style = MaterialTheme.typography.bodyLarge)
        if (!subtitle.isNullOrEmpty()) Text(subtitle, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

/** Opens a page: letter badge, name, summary of what's set, optional value on the right, chevron. */
@Composable
fun SettingsNavRow(mono: String, title: String, subtitle: String?, onClick: () -> Unit, value: String? = null, valueTone: Tone? = null, selected: Boolean = false) {
    Row(
        Modifier.fillMaxWidth().clickable(role = Role.Button, onClick = onClick)
            .background(if (selected) MaterialTheme.colorScheme.primary.copy(alpha = 0.14f) else Color.Transparent)
            .heightIn(min = 64.dp).padding(horizontal = 14.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Mono(mono)
        Labels(title, subtitle, Modifier.weight(1f))
        if (!value.isNullOrEmpty()) Text(value, style = MaterialTheme.typography.labelMedium, color = valueTone?.color() ?: MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
        Icon(Icons.AutoMirrored.Rounded.KeyboardArrowRight, null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

/** An on/off setting. The whole row toggles it. */
@Composable
fun SettingsSwitchRow(title: String, subtitle: String?, checked: Boolean, onChange: (Boolean) -> Unit, enabled: Boolean = true) {
    Row(
        Modifier.fillMaxWidth().clickable(enabled = enabled, role = Role.Switch) { onChange(!checked) }
            .heightIn(min = 60.dp).padding(horizontal = 14.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Labels(title, subtitle, Modifier.weight(1f))
        Switch(checked = checked, onCheckedChange = null, enabled = enabled)
    }
}

/** One choice among a few: pill buttons that wrap. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SettingsChoiceRow(title: String, subtitle: String?, options: List<String>, selected: Int, onSelect: (Int) -> Unit, enabled: Boolean = true) {
    Column(Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        if (title.isNotEmpty()) Labels(title, subtitle, Modifier.fillMaxWidth())
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            options.forEachIndexed { i, label ->
                val on = i == selected
                Box(
                    Modifier.clip(CircleShape)
                        .then(if (on) Modifier.background(MaterialTheme.colorScheme.primary) else Modifier.border(BorderStroke(1.dp, MaterialTheme.colorScheme.outline), CircleShape))
                        .clickable(enabled = enabled, role = Role.RadioButton) { onSelect(i) }
                        .heightIn(min = 40.dp).padding(horizontal = 14.dp),
                    contentAlignment = Alignment.Center,
                ) {
                    Text(label, style = MaterialTheme.typography.labelLarge,
                        color = if (on) MaterialTheme.colorScheme.onPrimary else MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
    }
}

/**
 * A service or device (PC, ChatGPT, Google…): badge, name, detail, status pill and one action. When [content] is given,
 * tapping the row opens its details right below (sign-in, client ID, disconnect…).
 */
@Composable
fun SettingsAccountRow(
    mono: String, title: String, subtitle: String?, status: SettingStatus?,
    action: String? = null, onAction: () -> Unit = {},
    expanded: Boolean = false, onExpand: ((Boolean) -> Unit)? = null, step: Boolean = false,
    content: (@Composable ColumnScope.() -> Unit)? = null,
) {
    Column(Modifier.fillMaxWidth()) {
        Row(
            Modifier.fillMaxWidth()
                .then(if (content != null && onExpand != null) Modifier.clickable(role = Role.Button) { onExpand(!expanded) } else Modifier)
                .heightIn(min = 64.dp).padding(start = 14.dp, end = 8.dp, top = 10.dp, bottom = 10.dp),
            verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Mono(mono, filled = step)
            Labels(title, subtitle, Modifier.weight(1f))
            status?.let { StatusPill(it.text, it.tone.color()) }
            if (action != null) TextButton(onClick = onAction) { Text(action, maxLines = 1) }
            else if (content != null) Icon(if (expanded) Icons.Rounded.KeyboardArrowUp else Icons.Rounded.KeyboardArrowDown, if (expanded) "Chiudi" else "Apri",
                tint = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(end = 6.dp))
        }
        if (content != null) AnimatedVisibility(expanded) {
            Column(Modifier.fillMaxWidth().padding(start = 14.dp, end = 14.dp, bottom = 14.dp), verticalArrangement = Arrangement.spacedBy(8.dp), content = content)
        }
    }
}

/** A read-only fact: name on the left, value on the right. */
@Composable
fun SettingsValueRow(title: String, value: String, subtitle: String? = null, valueColor: Color? = null) {
    Row(
        Modifier.fillMaxWidth().heightIn(min = 52.dp).padding(horizontal = 14.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Labels(title, subtitle, Modifier.weight(1f))
        Text(value, Modifier.widthIn(max = 220.dp), style = MaterialTheme.typography.bodyMedium, color = valueColor ?: MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

/** Explanation inside a group. */
@Composable
fun SettingsNote(text: String, color: Color? = null) {
    Text(text, Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 12.dp), style = MaterialTheme.typography.bodySmall,
        color = color ?: MaterialTheme.colorScheme.onSurfaceVariant)
}

/** Any other control (text field, slider, list) placed inside a group with the rows' padding. */
@Composable
fun SettingsBlock(content: @Composable ColumnScope.() -> Unit) {
    Column(Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 10.dp), verticalArrangement = Arrangement.spacedBy(8.dp), content = content)
}

enum class ButtonKind { PRIMARY, PLAIN, DANGER }

@Composable
fun SettingsButton(text: String, onClick: () -> Unit, kind: ButtonKind = ButtonKind.PLAIN, enabled: Boolean = true) {
    Box(Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 8.dp)) {
        val m = Modifier.fillMaxWidth().heightIn(min = 44.dp)
        when (kind) {
            ButtonKind.PRIMARY -> Button(onClick, m, enabled = enabled) { Text(text) }
            ButtonKind.PLAIN -> OutlinedButton(onClick, m, enabled = enabled) { Text(text) }
            ButtonKind.DANGER -> OutlinedButton(onClick, m, enabled = enabled, border = BorderStroke(1.dp, Tokens.danger.copy(alpha = 0.5f))) { Text(text, color = Tokens.danger) }
        }
    }
}

/** "Mostra le impostazioni avanzate (N)": the technical settings stay hidden until asked for. */
@Composable
fun AdvancedToggle(shown: Boolean, count: Int, onToggle: () -> Unit) {
    OutlinedButton(onToggle, Modifier.fillMaxWidth().heightIn(min = 48.dp), shape = RoundedCornerShape(Tokens.radiusM),
        border = BorderStroke(1.dp, MaterialTheme.colorScheme.outline)) {
        Icon(Icons.Rounded.Tune, null, Modifier.size(18.dp))
        Spacer(Modifier.width(8.dp))
        Text(if (shown) "Nascondi le impostazioni avanzate" else "Mostra le impostazioni avanzate" + if (count > 0) " ($count)" else "")
    }
}

/** Scrolling column of a page, at most [maxWidth] wide so rows stay readable on a tablet. */
@Composable
fun SettingsColumn(modifier: Modifier = Modifier, maxWidth: Dp = 720.dp, content: @Composable ColumnScope.() -> Unit) {
    Box(modifier.fillMaxSize().verticalScroll(rememberScrollState()), contentAlignment = Alignment.TopCenter) {
        Column(
            Modifier.widthIn(max = maxWidth).fillMaxWidth().padding(start = Tokens.pad, end = Tokens.pad, bottom = 32.dp),
            verticalArrangement = Arrangement.spacedBy(18.dp), content = content,
        )
    }
}

/** Width from which Settings shows the list and the open page side by side. */
val SettingsWideFrom = 840.dp

/** Phone: one page at a time. Tablet or a wide window: list on the left, the open page on the right. */
@Composable
fun SettingsLayout(wide: Boolean, showDetail: Boolean, list: @Composable () -> Unit, detail: @Composable () -> Unit) {
    if (!wide) {
        Box(Modifier.fillMaxSize()) { if (showDetail) detail() else list() }
        return
    }
    Row(Modifier.fillMaxSize()) {
        Box(Modifier.width(380.dp).fillMaxHeight()) { list() }
        Box(Modifier.width(1.dp).fillMaxHeight().background(MaterialTheme.colorScheme.outlineVariant))
        Box(Modifier.weight(1f).fillMaxHeight()) { detail() }
    }
}

/** What the main list says under each page name (current choices), filled by the screen. */
data class SettingsSummary(
    val text: Map<SettingsPage, String> = emptyMap(),
    /** Next to "Account e collegamenti": e.g. "2 da fare". */
    val accountsBadge: String? = null,
)

/**
 * The main list: search, the quick switches ([quick]), then Collegamenti, Aurora, App and Strumenti. With a query it
 * shows the matching settings instead, each opening its page.
 */
@Composable
fun SettingsHome(
    summary: SettingsSummary, query: String, onQuery: (String) -> Unit,
    onOpen: (SettingsEntry) -> Unit, selected: SettingsPage? = null,
    quick: @Composable ColumnScope.() -> Unit = {},
) {
    SettingsColumn {
        SettingsHeader(SettingsPage.HOME.title, SettingsPage.HOME.subtitle, null)
        SettingsSearchField(query, onQuery)
        if (query.isNotBlank()) {
            val results = SettingsCatalog.search(query)
            if (results.isEmpty()) Text("Nessuna impostazione trovata per “${query.trim()}”.", Modifier.padding(8.dp), color = MaterialTheme.colorScheme.onSurfaceVariant)
            else SettingsSection("Risultati (${results.size})") {
                results.forEachIndexed { i, r ->
                    if (i > 0) RowDivider()
                    SettingsNavRow(r.label.take(1).uppercase().ifEmpty { "·" }, r.label, r.path, { onOpen(r) })
                }
            }
            return@SettingsColumn
        }
        SettingsSection("Rapide", content = quick)
        fun open(p: SettingsPage) = onOpen(SettingsEntry(p.title, p))
        @Composable fun nav(p: SettingsPage, value: String? = null, tone: Tone? = null) =
            SettingsNavRow(p.mono, p.title, summary.text[p] ?: p.subtitle, { open(p) }, value, tone, selected = selected == p)
        SettingsSection("Collegamenti") { nav(SettingsPage.ACCOUNTS, summary.accountsBadge, Tone.WARN) }
        SettingsSection("Aurora") {
            nav(SettingsPage.BRAIN); RowDivider(); nav(SettingsPage.VOICE); RowDivider(); nav(SettingsPage.PERMISSIONS); RowDivider(); nav(SettingsPage.MEMORY)
        }
        SettingsSection("App") {
            nav(SettingsPage.APPEARANCE); RowDivider(); nav(SettingsPage.NOTIFICATIONS); RowDivider(); nav(SettingsPage.BACKUP); RowDivider(); nav(SettingsPage.NEW_DEVICE); RowDivider(); nav(SettingsPage.UPDATES)
        }
        SettingsSection("Strumenti") {
            SettingsTool.entries.forEachIndexed { i, t ->
                if (i > 0) RowDivider()
                SettingsNavRow(t.title.take(1), t.title, t.subtitle, { onOpen(SettingsEntry(t.title, tool = t)) })
            }
        }
    }
}

/**
 * A page: header, base groups, the advanced switch with its groups, then the danger zone. [advancedCount] is how many
 * settings the advanced part holds (0 = no switch).
 */
@Composable
fun SettingsPageScaffold(
    page: SettingsPage, onBack: (() -> Unit)?, showAdvanced: Boolean, onToggleAdvanced: () -> Unit, advancedCount: Int = 0,
    headerExtra: @Composable () -> Unit = {},
    advanced: @Composable ColumnScope.() -> Unit = {},
    danger: (@Composable ColumnScope.() -> Unit)? = null,
    content: @Composable ColumnScope.() -> Unit,
) {
    SettingsColumn {
        SettingsHeader(page.title, page.subtitle, onBack, headerExtra)
        content()
        if (advancedCount > 0) {
            AdvancedToggle(showAdvanced, advancedCount, onToggleAdvanced)
            if (showAdvanced) advanced()
        }
        if (danger != null) SettingsSection("Zona pericolo", SectionKind.DANGER, danger)
    }
}

/**
 * The look of a settings card that can also sit inside a page: on its own a glass card with [header]; [embedded]
 * (opened from a row of "Account e collegamenti") just the content, since the row already names it.
 */
@Composable
fun CardOrInline(embedded: Boolean, header: @Composable ColumnScope.() -> Unit, content: @Composable ColumnScope.() -> Unit) {
    if (embedded) Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(6.dp), content = content)
    else GlassCard(Modifier.fillMaxWidth()) { header(); content() }
}

/** True when the width allows two columns. */
@Composable
fun rememberSettingsWide(content: @Composable (wide: Boolean) -> Unit) {
    BoxWithConstraints(Modifier.fillMaxSize()) { content(maxWidth >= SettingsWideFrom) }
}
