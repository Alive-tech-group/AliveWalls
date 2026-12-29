package com.alivewall.app

import android.app.Application
import com.alivewall.app.data.DiscoverService
import com.alivewall.app.data.SettingsRepository
import com.alivewall.app.data.WallpaperImporter
import com.alivewall.app.data.WallpaperRepository
import com.alivewall.app.theming.SystemColorThemer

class AliveWallApp : Application() {
    lateinit var settingsRepository: SettingsRepository
        private set
    lateinit var wallpaperRepository: WallpaperRepository
        private set
    lateinit var wallpaperImporter: WallpaperImporter
        private set
    lateinit var discoverService: DiscoverService
        private set
    lateinit var systemColorThemer: SystemColorThemer
        private set

    override fun onCreate() {
        super.onCreate()
        settingsRepository = SettingsRepository(this)
        wallpaperRepository = WallpaperRepository(this)
        wallpaperImporter = WallpaperImporter(this, wallpaperRepository)
        discoverService = DiscoverService(this)
        systemColorThemer = SystemColorThemer(this, wallpaperRepository)
    }
}
