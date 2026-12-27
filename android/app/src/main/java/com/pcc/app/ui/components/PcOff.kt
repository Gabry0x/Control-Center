package com.pcc.app.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.PowerOff
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.toRect
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.ColorMatrix
import androidx.compose.ui.graphics.Paint
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.Tokens

/** No colour and faded: what a control of the main PC looks like while it is off. */
private fun Modifier.greyedOut(): Modifier = drawWithContent {
    val grey = Paint().apply {
        alpha = 0.6f
        colorFilter = ColorFilter.colorMatrix(ColorMatrix().apply { setToSaturation(0f) })
    }
    drawIntoCanvas { canvas ->
        canvas.saveLayer(size.toRect(), grey)
        drawContent()
        canvas.restore()
    }
}

/** While [off], [content] turns grey, does not react to touches and says why. */
@Composable
fun PcOffGate(off: Boolean, modifier: Modifier = Modifier, content: @Composable () -> Unit) {
    Box(modifier, propagateMinConstraints = true) {
        Box(if (off) Modifier.greyedOut().clearAndSetSemantics { } else Modifier, propagateMinConstraints = true) { content() }
        if (off) {
            val touches = remember { MutableInteractionSource() }
            Box(Modifier.matchParentSize().clickable(touches, indication = null) { }.semantics { contentDescription = "PC spento" }.padding(8.dp), Alignment.TopEnd) {
                Row(
                    Modifier.background(MaterialTheme.colorScheme.surface.copy(alpha = 0.92f), RoundedCornerShape(50))
                        .border(1.dp, Tokens.muted.copy(alpha = 0.5f), RoundedCornerShape(50))
                        .padding(horizontal = 10.dp, vertical = 5.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Icon(Icons.Rounded.PowerOff, null, Modifier.size(14.dp), tint = Tokens.muted)
                    Spacer(Modifier.width(5.dp))
                    Text("PC spento", style = MaterialTheme.typography.labelMedium, color = Tokens.muted, maxLines = 1)
                }
            }
        }
    }
}

/** Top of a screen while the main PC is off: what the grey means, and the button that wakes it. */
@Composable
fun PcOffBanner(onWake: () -> Unit) {
    GlassCard(tint = Tokens.muted) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Icon(Icons.Rounded.PowerOff, null, tint = Tokens.muted)
            Column(Modifier.weight(1f)) {
                Text("PC spento", style = MaterialTheme.typography.titleSmall)
                Text("I comandi del PC sono in grigio. Il resto funziona.", style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            Button(onClick = onWake) { Text("Accendi") }
        }
    }
}
