package com.pcc.app.ui.components

import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.ui.graphics.vector.ImageVector

/**
 * Icon keys stored in the workspace → Material icons. Brand keys (discord, steam, …) map to a neutral
 * glyph: brand logos are trademarks and are not bundled.
 */
object IconRegistry {
    val icons: Map<String, ImageVector> = linkedMapOf(
        "bolt" to Icons.Filled.Bolt, "home" to Icons.Filled.Home, "dashboard" to Icons.Filled.Dashboard,
        "sports_esports" to Icons.Filled.SportsEsports, "graphic_eq" to Icons.Filled.GraphicEq, "music_note" to Icons.Filled.MusicNote,
        "work" to Icons.Filled.Work, "settings" to Icons.Filled.Settings, "school" to Icons.Filled.School, "science" to Icons.Filled.Science,
        "calculate" to Icons.Filled.Calculate, "memory" to Icons.Filled.Memory, "monitor_heart" to Icons.Filled.MonitorHeart,
        "lock" to Icons.Filled.Lock, "volume_off" to Icons.Filled.VolumeOff, "volume_up" to Icons.Filled.VolumeUp, "volume_down" to Icons.Filled.VolumeDown,
        "headphones" to Icons.Filled.Headphones, "headset_mic" to Icons.Filled.HeadsetMic, "mic" to Icons.Filled.Mic, "mic_off" to Icons.Filled.MicOff,
        "groups" to Icons.Filled.Groups, "skip_previous" to Icons.Filled.SkipPrevious, "skip_next" to Icons.Filled.SkipNext,
        "play_arrow" to Icons.Filled.PlayArrow, "pause" to Icons.Filled.Pause, "equalizer" to Icons.Filled.Equalizer,
        "public" to Icons.Filled.Public, "language" to Icons.Filled.Language, "code" to Icons.Filled.Code, "terminal" to Icons.Filled.Terminal,
        "folder" to Icons.Filled.Folder, "description" to Icons.Filled.Description, "apps" to Icons.Filled.Apps,
        "power_settings_new" to Icons.Filled.PowerSettingsNew, "restart_alt" to Icons.Filled.RestartAlt, "bedtime" to Icons.Filled.Bedtime,
        "rocket_launch" to Icons.Filled.RocketLaunch, "playlist_play" to Icons.Filled.PlaylistPlay, "chat" to Icons.Filled.Chat,
        "videocam" to Icons.Filled.Videocam, "photo_camera" to Icons.Filled.PhotoCamera, "light" to Icons.Filled.Lightbulb,
        "commit" to Icons.Filled.Commit, "cloud" to Icons.Filled.Cloud, "star" to Icons.Filled.Star, "favorite" to Icons.Filled.Favorite,
        "timer" to Icons.Filled.Timer, "auto_awesome" to Icons.Filled.AutoAwesome, "extension" to Icons.Filled.Extension,
        "keyboard" to Icons.Filled.Keyboard, "mouse" to Icons.Filled.Mouse, "screenshot" to Icons.Filled.Screenshot, "speed" to Icons.Filled.Speed,
        "thermostat" to Icons.Filled.Thermostat, "storage" to Icons.Filled.Storage, "wifi" to Icons.Filled.Wifi, "computer" to Icons.Filled.Computer,
    )

    private val brands = mapOf(
        "discord" to Icons.Filled.Forum, "steam" to Icons.Filled.SportsEsports, "spotify" to Icons.Filled.MusicNote,
        "valorant" to Icons.Filled.GpsFixed, "chrome" to Icons.Filled.Public, "obs" to Icons.Filled.Videocam, "matlab" to Icons.Filled.Calculate,
    )

    fun get(key: String?): ImageVector = icons[key] ?: brands[key] ?: Icons.Filled.Bolt
}
