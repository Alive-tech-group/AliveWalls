package com.alivewall.app.data

import android.content.Context
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.NetworkType
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import com.alivewall.app.AliveWallApp
import java.util.concurrent.TimeUnit

/**
 * Lightweight background worker running every 4 hours (only when connected to network)
 * to check for new AliveWall releases and record the check timestamp.
 */
class UpdateCheckWorker(
    appContext: Context,
    params: WorkerParameters
) : CoroutineWorker(appContext, params) {

    override suspend fun doWork(): Result {
        val app = applicationContext as? AliveWallApp ?: return Result.success()
        val settings = app.settingsRepository.getCurrent()
        if (!settings.autoCheckUpdates) return Result.success()

        val versionName = runCatching {
            app.packageManager.getPackageInfo(app.packageName, 0).versionName ?: "1.0.1"
        }.getOrDefault("1.0.1")

        UpdateChecker.checkLatestRelease(app, versionName)
        app.settingsRepository.recordUpdateCheckTime(System.currentTimeMillis())
        return Result.success()
    }

    companion object {
        private const val WORK_NAME = "alivewall_update_check_4h"
        const val CHECK_INTERVAL_MS = 4L * 60L * 60L * 1000L

        fun schedule(context: Context, enabled: Boolean) {
            val wm = WorkManager.getInstance(context)
            if (!enabled) {
                wm.cancelUniqueWork(WORK_NAME)
                return
            }
            val constraints = Constraints.Builder()
                .setRequiredNetworkType(NetworkType.CONNECTED)
                .build()
            val request = PeriodicWorkRequestBuilder<UpdateCheckWorker>(4, TimeUnit.HOURS)
                .setConstraints(constraints)
                .build()
            wm.enqueueUniquePeriodicWork(
                WORK_NAME,
                ExistingPeriodicWorkPolicy.KEEP,
                request
            )
        }
    }
}
