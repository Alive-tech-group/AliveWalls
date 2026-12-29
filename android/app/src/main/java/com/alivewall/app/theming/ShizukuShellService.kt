package com.alivewall.app.theming

import android.content.Context
import android.os.Process
import androidx.annotation.Keep
import java.io.BufferedReader
import java.io.InputStreamReader
import java.util.concurrent.TimeUnit
import kotlin.system.exitProcess

/**
 * Privileged Shizuku UserService running in Shizuku's shell (UID 2000) or root (UID 0) process.
 * Delegates FabricatedOverlay commits to [FabricatedOverlayApplier] (supporting Android 12–16).
 */
@Keep
class ShizukuShellService : IShizukuShellService.Stub {

    @Suppress("unused")
    constructor() : super()

    @Suppress("unused")
    constructor(@Suppress("UNUSED_PARAMETER") context: Context) : super()

    override fun getProcessUid(): Int = Process.myUid()

    override fun runShell(command: String?): String {
        val cmd = command?.trim().orEmpty()
        if (cmd.isEmpty()) return "ERR:EMPTY"
        val allowed =
            (cmd.startsWith("settings get secure ") && cmd.contains("theme_customization_overlay_packages")) ||
                (cmd.startsWith("settings put secure ") && cmd.contains("theme_customization_overlay_packages")) ||
                (cmd.startsWith("settings delete secure ") && cmd.contains("theme_customization_overlay_packages")) ||
                (cmd.startsWith("settings get system ") && cmd.contains("wallpapertheme_state")) ||
                (cmd.startsWith("settings put system ") && cmd.contains("wallpapertheme_state")) ||
                cmd.startsWith("cmd overlay list") ||
                cmd == "cmd overlay disable android:SemWT_G_MonetPalette" ||
                cmd == "cmd overlay enable android:SemWT_G_MonetPalette" ||
                cmd == "pm grant com.alivewall.app android.permission.WRITE_SECURE_SETTINGS"

        if (!allowed) {
            return "ERR:FORBIDDEN_COMMAND"
        }

        return try {
            val process = ProcessBuilder("sh", "-c", cmd)
                .redirectErrorStream(true)
                .start()
            val out = StringBuilder()
            BufferedReader(InputStreamReader(process.inputStream)).use { reader ->
                var line: String?
                while (reader.readLine().also { line = it } != null) {
                    if (out.isNotEmpty()) out.append('\n')
                    out.append(line)
                }
            }
            val finished = process.waitFor(8, TimeUnit.SECONDS)
            if (!finished) {
                process.destroyForcibly()
                return "ERR:TIMEOUT"
            }
            val code = process.exitValue()
            if (code == 0) "OK:$out" else "ERR:EXIT_$code:$out"
        } catch (t: Throwable) {
            "ERR:${t.message ?: "EXEC_FAILED"}"
        }
    }

    override fun applyFabricatedOverlay(resourceNames: Array<out String>?, argbColors: IntArray?): String {
        if (resourceNames == null || argbColors == null) return "ERR:NULL_ARGS"
        return FabricatedOverlayApplier.apply(resourceNames, argbColors)
    }

    override fun clearFabricatedOverlay(): String {
        return FabricatedOverlayApplier.clear()
    }

    override fun destroy() {
        exitProcess(0)
    }
}
