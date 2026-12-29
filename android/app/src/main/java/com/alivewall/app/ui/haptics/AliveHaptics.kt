package com.alivewall.app.ui.haptics

import android.content.Context
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.platform.LocalContext

class AliveHaptics(
    context: Context,
    private val enabledProvider: () -> Boolean
) {
    private val vibrator: Vibrator? = runCatching {
        val manager = context.getSystemService(Context.VIBRATOR_MANAGER_SERVICE) as? VibratorManager
        manager?.defaultVibrator
    }.getOrNull()

    private fun playComposition(vararg primitives: Pair<Int, Float>, delayMs: Int = 0, fallbackPredefined: Int) {
        if (!enabledProvider()) return
        val v = vibrator ?: return
        if (!v.hasVibrator()) return

        runCatching {
            val ids = primitives.map { it.first }.toIntArray()
            if (v.areAllPrimitivesSupported(*ids)) {
                val comp = VibrationEffect.startComposition()
                primitives.forEachIndexed { index, (id, scale) ->
                    val d = if (index == 0) 0 else delayMs
                    comp.addPrimitive(id, scale.coerceIn(0.1f, 1.0f), d)
                }
                v.vibrate(comp.compose())
            } else {
                v.vibrate(VibrationEffect.createPredefined(fallbackPredefined))
            }
        }
    }

    fun click() = playComposition(
        VibrationEffect.Composition.PRIMITIVE_CLICK to 0.55f,
        fallbackPredefined = VibrationEffect.EFFECT_CLICK
    )

    fun tick() = playComposition(
        VibrationEffect.Composition.PRIMITIVE_TICK to 0.40f,
        fallbackPredefined = VibrationEffect.EFFECT_TICK
    )

    fun lowTick() = playComposition(
        VibrationEffect.Composition.PRIMITIVE_LOW_TICK to 0.35f,
        fallbackPredefined = VibrationEffect.EFFECT_TICK
    )

    fun thud() = playComposition(
        VibrationEffect.Composition.PRIMITIVE_THUD to 0.65f,
        fallbackPredefined = VibrationEffect.EFFECT_HEAVY_CLICK
    )

    fun confirm() = playComposition(
        VibrationEffect.Composition.PRIMITIVE_QUICK_RISE to 0.55f,
        VibrationEffect.Composition.PRIMITIVE_CLICK to 0.78f,
        delayMs = 45,
        fallbackPredefined = VibrationEffect.EFFECT_DOUBLE_CLICK
    )

    fun error() = playComposition(
        VibrationEffect.Composition.PRIMITIVE_TICK to 0.6f,
        VibrationEffect.Composition.PRIMITIVE_TICK to 0.8f,
        delayMs = 60,
        fallbackPredefined = VibrationEffect.EFFECT_DOUBLE_CLICK
    )
}

val LocalAliveHaptics = staticCompositionLocalOf<AliveHaptics> {
    error("LocalAliveHaptics not provided")
}

@Composable
fun rememberAliveHaptics(enabled: Boolean): AliveHaptics {
    val context = LocalContext.current
    val enabledRef = remember { booleanArrayOf(enabled) }
    enabledRef[0] = enabled
    return remember(context) {
        AliveHaptics(context) { enabledRef[0] }
    }
}
