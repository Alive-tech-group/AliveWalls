package com.alivewall.app.ui.components

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.size
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/**
 * Official AliveWall geometric "A" brand mark rendered as a crisp vector Canvas.
 * Dynamically adapts its colors to the active Material You / wallpaper accent palette.
 */
@Composable
fun AliveBrandMark(
    modifier: Modifier = Modifier,
    size: Dp = 32.dp,
    containerColor: Color = MaterialTheme.colorScheme.primaryContainer,
    markColor: Color = MaterialTheme.colorScheme.primary
) {
    Canvas(modifier = modifier.size(size)) {
        val sx = this.size.width / 512f
        val sy = this.size.height / 512f
        val radius = 112f * sx

        drawRoundRect(
            color = containerColor,
            cornerRadius = CornerRadius(radius, radius)
        )

        val path = Path().apply {
            moveTo(112f * sx, 340f * sy)
            lineTo(218f * sx, 164f * sy)
            quadraticTo(256f * sx, 103f * sy, 294f * sx, 164f * sy)
            lineTo(400f * sx, 340f * sy)
            quadraticTo(357f * sx, 367f * sy, 322f * sx, 328f * sy)
            lineTo(256f * sx, 239f * sy)
            lineTo(190f * sx, 328f * sy)
            quadraticTo(155f * sx, 367f * sy, 112f * sx, 340f * sy)
            close()
        }
        drawPath(path = path, color = markColor)
    }
}
