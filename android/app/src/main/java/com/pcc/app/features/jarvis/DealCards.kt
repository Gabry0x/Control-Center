package com.pcc.app.features.jarvis

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.pcc.core.jarvis.JarvisDeal
import com.pcc.core.jarvis.JarvisDeals
import com.pcc.core.jarvis.JarvisOffer

/** The discount codes and offers Aurora found, one card each; the code is copied with one tap. */
@Composable
fun DealCards(deals: JarvisDeals, modifier: Modifier = Modifier) {
    Column(modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        deals.codes.forEach { CodeCard(it) }
        deals.offers.forEach { OfferCard(it) }
    }
}

@Composable
private fun DealCard(content: @Composable () -> Unit) {
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(Color(0xDD14141B))
        .border(1.dp, Color(0xFF2E2E38), RoundedCornerShape(14.dp)).padding(horizontal = 14.dp, vertical = 11.dp)) { content() }
}

@Composable
private fun CodeCard(deal: JarvisDeal) {
    val clipboard = LocalClipboardManager.current
    var copied by remember(deal.code) { mutableStateOf(false) }
    DealCard {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(deal.code, style = MaterialTheme.typography.titleLarge.copy(fontFamily = FontFamily.Monospace, fontWeight = FontWeight.Bold, letterSpacing = 1.5.sp),
                color = Color(0xFFECE8FF), modifier = Modifier.weight(1f))
            Box(Modifier.clip(RoundedCornerShape(50)).background(Color(0x227C5CFF)).border(1.dp, Color(0x66A78BFA), RoundedCornerShape(50))
                .clickable { clipboard.setText(AnnotatedString(deal.code)); copied = true }.padding(horizontal = 16.dp, vertical = 8.dp)) {
                Text(if (copied) "Copiato" else "Copia", style = MaterialTheme.typography.bodyMedium, color = Color(0xFFD6CCFF))
            }
        }
        deal.discount?.let { Text("$it di sconto", style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.SemiBold, color = Color(0xFFECE8FF)) }
        Text((deal.conditions.ifEmpty { listOf("Condizioni non indicate") } + (deal.expires?.let { "fino al $it" } ?: "scadenza non indicata")).joinToString(" · "),
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        val (label, color) = when (deal.reliability) {
            "buona" -> "Buona affidabilità" to Color(0xFF2DD4BF)
            "media" -> "Affidabilità media" to Color(0xFF93C5FD)
            else -> "Da provare, non sicuro" to Color(0xFFFBBF24)
        }
        Row(Modifier.padding(top = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(7.dp).clip(CircleShape).background(color))
            Spacer(Modifier.width(6.dp))
            Text(label, style = MaterialTheme.typography.labelMedium, color = color)
        }
        Text(deal.source, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

@Composable
private fun OfferCard(offer: JarvisOffer) {
    DealCard {
        Text(offer.title, style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.SemiBold, color = Color(0xFFECE8FF))
        Text("Offerta senza codice · " + (offer.expires?.let { "fino al $it · " } ?: "") + offer.source,
            style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}
