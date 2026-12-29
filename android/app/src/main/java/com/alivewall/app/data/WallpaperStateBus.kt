package com.alivewall.app.data

import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.asSharedFlow

sealed class WallpaperCommand {
    data object ReloadActiveWallpaper : WallpaperCommand()
    data class UpdateProperty(
        val wallpaperId: String,
        val key: String,
        val jsValueLiteral: String
    ) : WallpaperCommand()
    data class EffectsChanged(
        val wallpaperId: String,
        val effects: WallpaperVisualEffects
    ) : WallpaperCommand()
    data class SettingsChanged(val settings: EngineSettings) : WallpaperCommand()
}

object WallpaperStateBus {
    private val _commands = MutableSharedFlow<WallpaperCommand>(extraBufferCapacity = 32)
    val commands: SharedFlow<WallpaperCommand> = _commands.asSharedFlow()

    fun emit(command: WallpaperCommand) {
        _commands.tryEmit(command)
    }
}
