package com.pcc.app.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import com.pcc.app.ui.theme.parseColor

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun ColorPicker(selected: String, onSelect: (String) -> Unit) {
    FlowRow {
        PALETTE.forEach { hex ->
            Box(
                Modifier.padding(4.dp).size(32.dp).background(parseColor(hex), CircleShape)
                    .border(if (hex.equals(selected, true)) 3.dp else 0.dp, MaterialTheme.colorScheme.onSurface, CircleShape)
                    .clickable { onSelect(hex) },
            )
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun IconPicker(selected: String, tint: Color = MaterialTheme.colorScheme.primary, onSelect: (String) -> Unit) {
    FlowRow {
        IconRegistry.icons.forEach { (key, icon) ->
            Box(
                Modifier.padding(3.dp).size(40.dp)
                    .background(if (key == selected) tint.copy(alpha = 0.3f) else MaterialTheme.colorScheme.surfaceVariant, RoundedCornerShape(10.dp))
                    .clickable { onSelect(key) },
                contentAlignment = Alignment.Center,
            ) { Icon(icon, key, tint = if (key == selected) tint else MaterialTheme.colorScheme.onSurfaceVariant) }
        }
    }
}
