package com.pcc.app.features.jarvis

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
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
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.Lock
import androidx.compose.material.icons.rounded.Mic
import androidx.compose.material.icons.rounded.PanTool
import androidx.compose.material.icons.rounded.RadioButtonChecked
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.Tokens
import com.pcc.core.jarvis.BrowserProgress
import com.pcc.core.jarvis.JarvisConfirmation

/** The screens of Aurora's browser: navigating, "lo invio?", "tocca a te" and the answer. */
@Composable
fun BrowserProgressScreen(progress: BrowserProgress, picture: ImageBitmap?, onStop: () -> Unit, onClose: () -> Unit) {
    if (progress.running) {
        BrowserFrame("Aurora sta navigando", progress.site, picture,
            footer = { SecondButton("Ferma", onStop) }) {
            progress.steps.forEach { StepLine(Icons.Rounded.Check, Tokens.ok, it, muted = true) }
            progress.now?.let { StepLine(Icons.Rounded.RadioButtonChecked, Tokens.violetLight, it, muted = false) }
            if (progress.step > 0) Note("Passo ${progress.step} di ${progress.max} al massimo")
        }
    } else {
        BrowserFrame(if (progress.done) "Fatto" else "Mi sono fermata", progress.site, null, footer = { MainButton("Chiudi", onClose) }) {
            Text(progress.answer.orEmpty(), style = MaterialTheme.typography.bodyLarge)
            if (progress.open) Note("La pagina è aperta sul PC se vuoi controllarla.")
        }
    }
}

@Composable
fun BrowserQuestionScreen(request: JarvisConfirmation, picture: ImageBitmap?, listening: Boolean, onYes: () -> Unit, onNo: () -> Unit) {
    val yes = request.yes ?: "Conferma"
    val voice = if (!listening) "Senza risposta in 2 minuti non faccio nulla."
        else if (request.done) "Ti ascolto: dì «fatto»." else "Ti ascolto: dì «sì» o «no». Senza risposta in 2 minuti non faccio nulla."
    val footer: @Composable ColumnScope.() -> Unit = {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally), verticalAlignment = Alignment.CenterVertically) {
            if (listening) Icon(Icons.Rounded.Mic, null, Modifier.size(16.dp), tint = Tokens.cyanLight)
            Text(voice, Modifier.weight(1f, fill = false), style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center)
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            SecondButton(request.no ?: "Ferma", onNo)
            MainButton(yes, onYes)
        }
    }
    if (request.done) {
        BrowserFrame(request.title, request.site.orEmpty(), null, footer) {
            Column(Modifier.fillMaxWidth().padding(vertical = 12.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Icon(Icons.Rounded.PanTool, null, Modifier.size(44.dp), tint = Tokens.warn)
                Text("Il sito chiede un controllo che devi fare tu", style = MaterialTheme.typography.titleMedium, textAlign = TextAlign.Center)
                Text("Risolvilo nella finestra del browser sul PC. Poi premi «$yes» o dillo ad Aurora, e continuo da qui.",
                    style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center)
            }
        }
    } else {
        BrowserFrame(request.title, request.site.orEmpty(), picture, footer) {
            // The message names the button: needed when there is no picture or no list of what was written.
            if (picture == null || request.fields.isEmpty()) Text(request.message, style = MaterialTheme.typography.bodyMedium)
            request.fields.forEach { (label, value) ->
                Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                    Text(label, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    Text(value, style = MaterialTheme.typography.bodyMedium)
                    HorizontalDivider(Modifier.padding(top = 6.dp), color = MaterialTheme.colorScheme.outlineVariant)
                }
            }
            if (yes == "Invia") Text("Dopo l'invio non si può annullare.", style = MaterialTheme.typography.bodySmall, color = Tokens.warn)
        }
    }
}

/**
 * Header and buttons stay on screen; only what is between them scrolls. Full screen on a phone, a card on a tablet;
 * held sideways the picture of the page goes on the left.
 */
@Composable
private fun BrowserFrame(
    title: String, site: String, picture: ImageBitmap?,
    footer: @Composable ColumnScope.() -> Unit, detail: @Composable ColumnScope.() -> Unit,
) {
    // Its own text colour: the dialog it lives in has no Surface around, and text would come out black.
    CompositionLocalProvider(LocalContentColor provides MaterialTheme.colorScheme.onSurface) {
    BoxWithConstraints(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        val tablet = minOf(maxWidth, maxHeight) >= 600.dp
        val two = maxWidth > maxHeight && picture != null
        val short = maxHeight <= 500.dp
        val pad: Dp = if (tablet) 24.dp else 16.dp
        val shape = RoundedCornerShape(if (tablet) 28.dp else 0.dp)
        val size = if (tablet) Modifier.widthIn(max = minOf(if (two) 960.dp else 560.dp, maxWidth - 48.dp)).fillMaxWidth()
            .heightIn(max = maxHeight - 48.dp).border(BorderStroke(1.dp, MaterialTheme.colorScheme.outlineVariant), shape)
        else Modifier.fillMaxSize()
        Column(
            size.clip(shape).background(MaterialTheme.colorScheme.surface).padding(horizontal = pad, vertical = if (short) 12.dp else pad),
            verticalArrangement = Arrangement.spacedBy(if (short) 8.dp else 12.dp),
        ) {
            Header(title, site)
            // On a phone the middle takes all the room, so the buttons sit at the bottom; the tablet's card hugs it.
            val middle = Modifier.weight(1f, fill = !tablet)
            val actions: @Composable () -> Unit = { Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(10.dp), content = footer) }
            if (two) {
                Row(middle.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(pad)) {
                    Column(Modifier.width(if (tablet) 420.dp else 300.dp).verticalScroll(rememberScrollState())) { Picture(picture!!) }
                    Column(Modifier.weight(1f).then(if (tablet) Modifier else Modifier.fillMaxHeight()), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                        Column(Modifier.weight(1f, fill = !tablet).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp), content = detail)
                        actions()
                    }
                }
            } else {
                Column(middle.fillMaxWidth().verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    picture?.let { Picture(it) }
                    detail()
                }
                actions()
            }
        }
    }
    }
}

@Composable
private fun Header(title: String, site: String) {
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        // Aurora's ring, drawn flat: the hologram would cost frames over a page that already moves.
        Box(Modifier.size(36.dp).clip(CircleShape).background(Brush.radialGradient(0.45f to Color.Transparent, 1f to Tokens.cyan.copy(alpha = 0.55f)))
            .border(2.dp, Tokens.violetLight, CircleShape))
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.titleLarge, fontWeight = FontWeight.SemiBold)
            if (site.isNotEmpty()) Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                Icon(Icons.Rounded.Lock, null, Modifier.size(14.dp), tint = Tokens.cyanLight)
                // Never shortened: the end of a long address says whose site it really is.
                Text(site, style = MaterialTheme.typography.labelLarge, color = Tokens.cyanLight)
            }
        }
    }
}

@Composable
private fun Picture(picture: ImageBitmap) =
    Image(picture, "La pagina sul PC", Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)), contentScale = ContentScale.FillWidth)

@Composable
private fun StepLine(icon: ImageVector, tint: Color, text: String, muted: Boolean) {
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Icon(icon, null, Modifier.size(18.dp), tint = tint)
        Text(text, style = MaterialTheme.typography.bodyMedium, color = if (muted) MaterialTheme.colorScheme.onSurfaceVariant else MaterialTheme.colorScheme.onSurface)
    }
}

@Composable
private fun Note(text: String) = Text(text, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)

@Composable
private fun RowScope.MainButton(text: String, onClick: () -> Unit) =
    Button(onClick, Modifier.weight(1f).heightIn(min = 48.dp), colors = ButtonDefaults.buttonColors(containerColor = Tokens.violet, contentColor = Color.White)) { Text(text) }

@Composable
private fun ColumnScope.MainButton(text: String, onClick: () -> Unit) = Row(Modifier.fillMaxWidth()) { MainButton(text, onClick) }

@Composable
private fun RowScope.SecondButton(text: String, onClick: () -> Unit) =
    OutlinedButton(onClick, Modifier.weight(1f).heightIn(min = 48.dp), colors = ButtonDefaults.outlinedButtonColors(contentColor = MaterialTheme.colorScheme.onSurface)) { Text(text) }

@Composable
private fun ColumnScope.SecondButton(text: String, onClick: () -> Unit) = Row(Modifier.fillMaxWidth()) { SecondButton(text, onClick) }
