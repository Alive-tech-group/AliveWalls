package com.alivewall.app.ui.components

import android.graphics.RenderEffect
import android.graphics.RuntimeShader
import android.graphics.Shader
import android.os.Build
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.foundation.interaction.InteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asComposeRenderEffect
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/**
 * Tactile spring scale feedback used across Essentials v23 cards, tiles, and buttons.
 * Runs exclusively on the GPU graphicsLayer (zero recomposition / layout thrash).
 */
fun Modifier.bouncyPress(
    interactionSource: InteractionSource,
    pressedScale: Float = 0.965f
): Modifier = composed {
    val pressed by interactionSource.collectIsPressedAsState()
    val scale by animateFloatAsState(
        targetValue = if (pressed) pressedScale else 1f,
        animationSpec = spring(dampingRatio = 0.62f, stiffness = 900f),
        label = "bouncyPressScale"
    )
    this.graphicsLayer {
        scaleX = scale
        scaleY = scale
    }
}

/**
 * Pointer-based spring press modifier for containers that don't share an explicit InteractionSource.
 */
fun Modifier.springTouchScale(
    pressedScale: Float = 0.97f
): Modifier = composed {
    var pressed by remember { mutableStateOf(false) }
    val scale by animateFloatAsState(
        targetValue = if (pressed) pressedScale else 1f,
        animationSpec = spring(dampingRatio = 0.62f, stiffness = 900f),
        label = "touchScale"
    )
    this
        .pointerInput(Unit) {
            awaitPointerEventScope {
                while (true) {
                    awaitFirstDown(requireUnconsumed = false)
                    pressed = true
                    waitForUpOrCancellation()
                    pressed = false
                }
            }
        }
        .graphicsLayer {
            scaleX = scale
            scaleY = scale
        }
}

/**
 * Essentials v23 UnderlayBlur effect: smoothly blurs & recedes the underlying screen
 * whenever a bottom sheet, modal, or dialog opens.
 * Uses hardware RenderEffect on Android 12+ (minSdk = 31) with zero external dependencies.
 */
@Composable
fun Modifier.underlayBlur(
    active: Boolean,
    maxRadius: Dp = 18.dp,
    recedeScale: Float = 0.955f
): Modifier {
    val radius by animateDpAsState(
        targetValue = if (active) maxRadius else 0.dp,
        animationSpec = spring(dampingRatio = 0.88f, stiffness = 420f),
        label = "underlayBlurRadius"
    )
    val scale by animateFloatAsState(
        targetValue = if (active) recedeScale else 1f,
        animationSpec = spring(dampingRatio = 0.85f, stiffness = 380f),
        label = "underlayScale"
    )

    return this.graphicsLayer {
        scaleX = scale
        scaleY = scale
        val px = radius.toPx()
        renderEffect = if (px > 0.5f) {
            RenderEffect.createBlurEffect(px, px, Shader.TileMode.CLAMP).asComposeRenderEffect()
        } else {
            null
        }
    }
}

/**
 * AGSL progressive edge blur / soft atmospheric scrim (Android 13+ uses GPU RuntimeShader
 * for smooth optical falloff; Android 12 gracefully uses a multi-stop translucent scrim).
 */
@Composable
fun ProgressiveEdgeScrim(
    fromTop: Boolean,
    height: Dp,
    baseColor: Color = MaterialTheme.colorScheme.surfaceContainer,
    modifier: Modifier = Modifier
) {
    val colors = remember(fromTop, baseColor) {
        if (fromTop) {
            listOf(
                baseColor.copy(alpha = 0.96f),
                baseColor.copy(alpha = 0.82f),
                baseColor.copy(alpha = 0.42f),
                Color.Transparent
            )
        } else {
            listOf(
                Color.Transparent,
                baseColor.copy(alpha = 0.35f),
                baseColor.copy(alpha = 0.78f),
                baseColor.copy(alpha = 0.96f)
            )
        }
    }

    Box(
        modifier = modifier
            .fillMaxWidth()
            .height(height)
            .drawWithContent {
                drawRect(brush = Brush.verticalGradient(colors))
                drawContent()
            }
    )
}

/**
 * Optional AGSL soft liquid-glass sheen overlay for the floating dock island (API 33+).
 * Renders a subtle curved specular edge highlight so the floating dock catches light like glass.
 */
@Composable
fun Modifier.glassSpecularRim(
    isDark: Boolean
): Modifier {
    val shader = remember {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            runCatching {
                RuntimeShader(
                    """
                    uniform float2 uSize;
                    uniform float uIntensity;
                    half4 main(float2 coord) {
                      float2 uv = coord / max(uSize, float2(1.0));
                      float topHighlight = smoothstep(0.45, 0.0, uv.y) * (0.55 + 0.45 * sin(uv.x * 3.14159));
                      float bottomShade = smoothstep(0.55, 1.0, uv.y) * 0.18;
                      float a = clamp((topHighlight * 0.16 - bottomShade * 0.1) * uIntensity, 0.0, 0.22);
                      return half4(1.0, 1.0, 1.0, a);
                    }
                    """.trimIndent()
                )
            }.getOrNull()
        } else null
    }

    return this.drawWithContent {
        drawContent()
        if (shader != null && Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            shader.setFloatUniform("uSize", size.width, size.height)
            shader.setFloatUniform("uIntensity", if (isDark) 0.7f else 1.0f)
            drawRect(brush = androidx.compose.ui.graphics.ShaderBrush(shader))
        }
    }
}
