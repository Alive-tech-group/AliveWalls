package com.alivewall.app.theming

import android.content.Intent
import android.os.IBinder
import android.os.Process
import androidx.annotation.Keep
import com.topjohnwu.superuser.ipc.RootService
import java.io.BufferedReader
import java.io.InputStreamReader
import java.util.concurrent.TimeUnit

/**
 * UID 0 libsu RootService for AliveWall's Monet engine.
 * Runs in a dedicated root process so `IOverlayManager.commit(FabricatedOverlay)` works
 * atomically across all user profiles on Samsung One UI and AOSP Android 12–16.
 */
@Keep
class AliveRootOverlayService : RootService() {

    private val binder = object : IShizukuShellService.Stub() {
        override fun destroy() {
            stopSelf()
        }

        override fun getProcessUid(): Int = Process.myUid()

        override fun runShell(command: String?): String {
            val cmd = command?.trim().orEmpty()
            if (cmd.isEmpty()) return "ERR:EMPTY"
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
    }

    override fun onBind(intent: Intent): IBinder = binder
}
