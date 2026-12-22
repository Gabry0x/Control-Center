package com.pcc.app.ui.components

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.VisibilityOff
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.LocalPccColors
import com.pcc.app.ui.theme.Tokens

/* The pieces of the "Sezioni" tab (4.5.0): section chips / side list and the button tiles. Only drawing. */

@Composable
private fun panel(): Color = if (LocalPccColors.current.dark) CleanCard else MaterialTheme.colorScheme.surfaceContainer

@Composable
private fun edge(): Color = if (LocalPccColors.current.dark) CleanBorder else LocalPccColors.current.cardBorder

/** An icon in its colour on a light square of the same colour. */
@Composable
fun TintBadge(icon: ImageVector, color: Color, modifier: Modifier = Modifier, size: Int = 34) {
    Box(modifier.size(size.dp).clip(RoundedCornerShape((size / 3.2f).dp)).background(color.copy(alpha = 0.18f)), contentAlignment = Alignment.Center) {
        Icon(icon, null, tint = color, modifier = Modifier.size((size * 0.58f).dp))
    }
}

/** A section: as a chip on the phone, as a full row ([wide]) in the side list. */
@Composable
fun SectionChip(name: String, icon: ImageVector, color: Color, count: Int, selected: Boolean, hidden: Boolean, wide: Boolean, onClick: () -> Unit) {
    val shape = RoundedCornerShape(14.dp)
    Row(
        (if (wide) Modifier.fillMaxWidth() else Modifier).clip(shape)
            .background(if (selected) Tokens.violet.copy(alpha = 0.22f) else panel())
            .border(1.dp, if (selected) Tokens.violetLight.copy(alpha = 0.7f) else edge(), shape)
            .clickable(role = Role.Tab, onClick = onClick).semantics { this.selected = selected }
            .padding(horizontal = 10.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        TintBadge(icon, color, size = 28)
        Spacer(Modifier.width(8.dp))
        Text(name, style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = if (wide) Modifier.weight(1f) else Modifier)
        if (hidden) Icon(Icons.Rounded.VisibilityOff, "Nascosta", Modifier.padding(start = 6.dp).size(14.dp), tint = Tokens.muted)
        Spacer(Modifier.width(8.dp))
        Text("$count", style = MaterialTheme.typography.labelMedium, color = Tokens.muted)
    }
}

/** One button of a section. [badge] draws its icon; in edit mode the border is dashed. */
@OptIn(ExperimentalFoundationApi::class)
@Composable
fun ButtonTileFace(
    name: String, description: String?, color: Color, editing: Boolean, modifier: Modifier = Modifier,
    onClick: () -> Unit, onLongClick: () -> Unit, corner: @Composable () -> Unit = {}, badge: @Composable () -> Unit,
) {
    val shape = RoundedCornerShape(18.dp)
    val plain = edge()
    Box(
        modifier.clip(shape).background(panel()).background(color.copy(alpha = 0.06f))
            .then(if (editing) Modifier.drawWithContent {
                drawContent()
                val w = 1.5.dp.toPx()
                drawRoundRect(Tokens.violetLight, Offset(w / 2, w / 2), Size(size.width - w, size.height - w), CornerRadius(18.dp.toPx()),
                    style = Stroke(w, pathEffect = PathEffect.dashPathEffect(floatArrayOf(7.dp.toPx(), 5.dp.toPx()))))
            } else Modifier.border(1.dp, plain, shape))
            .combinedClickable(onClick = onClick, onLongClick = onLongClick)
            .padding(12.dp),
    ) {
        Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.SpaceBetween) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                badge()
                Spacer(Modifier.weight(1f))
                corner()
            }
            Column {
                Text(name, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                if (description != null) Text(description, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}
