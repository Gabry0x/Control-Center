package com.pcc.core.workspace

import com.pcc.core.model.Actions
import com.pcc.core.model.ButtonSize
import com.pcc.core.model.Category
import com.pcc.core.model.DashboardButton
import com.pcc.core.model.Feedback
import com.pcc.core.model.Macro
import com.pcc.core.model.Section
import com.pcc.core.model.Workspace

/** First-run workspace. Everything here is ordinary data the user can edit or delete. */
object DefaultWorkspace {
    fun create(): Workspace {
        val gamingSetup = Actions.sequence(
            "Gaming Setup",
            listOf(Actions.launch("discord", "Discord"), Actions.launch("steam", "Steam"), Actions.launch("spotify", "Spotify")),
            delayMs = 500,
        )
        return Workspace(
            categories = listOf(Category("main", "Main", 0), Category("work", "Work", 1)),
            sections = listOf(
                Section("home", "Home", "home", "#5B8DEF", "main", buttons = listOf(
                    DashboardButton("home_status", "PC status", Actions.of("hardware.status", "PC status"), "monitor_heart", "#26A69A", "CPU, GPU, RAM", ButtonSize(2, 1)),
                    DashboardButton("home_lock", "Lock", Actions.of("system.lock", "Lock PC"), "lock", "#78909C"),
                    DashboardButton("home_mute", "Mute", Actions.of("audio.mute", "Mute"), "volume_off", "#8D6E63"),
                )),
                Section("gaming", "Gaming", "sports_esports", "#7E57C2", "main", buttons = listOf(
                    DashboardButton("gaming_steam", "Steam", Actions.launch("steam", "Steam"), "steam", "#1B2838", "Launch Steam"),
                    DashboardButton("gaming_discord", "Discord", Actions.launch("discord", "Discord"), "discord", "#5865F2", "Launch Discord"),
                    DashboardButton("gaming_spotify", "Spotify", Actions.launch("spotify", "Spotify"), "spotify", "#1DB954", "Launch Spotify"),
                    DashboardButton("gaming_valorant", "Valorant", Actions.launch("valorant", "Valorant"), "valorant", "#FF4655", "Launch Valorant"),
                    DashboardButton("gaming_setup", "Gaming Setup", gamingSetup, "rocket_launch", "#AB47BC", "Discord + Steam + Spotify", ButtonSize(2, 1), Feedback.PULSE),
                    DashboardButton("gaming_shutdown", "Shutdown", Actions.of("system.shutdown", "Shutdown", "delaySeconds" to 10), "power_settings_new", "#E53935", "Turns the PC off after confirmation", feedback = Feedback.VIBRATE),
                )),
                Section("audio", "Audio", "graphic_eq", "#26A69A", "main", buttons = listOf(
                    DashboardButton("audio_30", "Volume 30%", Actions.of("audio.set_volume", "Volume 30%", "level" to 30), "volume_down", "#26A69A"),
                    DashboardButton("audio_70", "Volume 70%", Actions.of("audio.set_volume", "Volume 70%", "level" to 70), "volume_up", "#26A69A"),
                    DashboardButton("audio_gaming", "Gaming profile", Actions.of("audio.set_profile", "Gaming profile", "profile" to "gaming"), "headphones", "#00897B"),
                    DashboardButton("audio_meeting", "Meeting profile", Actions.of("audio.set_profile", "Meeting profile", "profile" to "meeting"), "groups", "#00897B"),
                )),
                Section("multimedia", "Multimedia", "music_note", "#1DB954", "main", buttons = listOf(
                    DashboardButton("mm_prev", "Previous", Actions.of("spotify.previous", "Previous"), "skip_previous", "#1DB954"),
                    DashboardButton("mm_play", "Play / Pause", Actions.of("spotify.play_pause", "Play / Pause"), "play_arrow", "#1DB954", size = ButtonSize(2, 1)),
                    DashboardButton("mm_next", "Next", Actions.of("spotify.next", "Next"), "skip_next", "#1DB954"),
                )),
                Section("productivity", "Productivity", "work", "#FFA726", "work", buttons = listOf(
                    DashboardButton("prod_chrome", "Chrome", Actions.launch("chrome", "Chrome"), "public", "#4285F4"),
                    DashboardButton("prod_github", "GitHub", Actions.web("https://github.com", "GitHub"), "code", "#24292F"),
                    DashboardButton("prod_docs", "Documents", Actions.of("files.open_folder", "Documents", "path" to "%USERPROFILE%\\Documents"), "folder", "#FFA726"),
                )),
                Section("system", "System", "settings", "#78909C", "main", buttons = listOf(
                    DashboardButton("sys_processes", "Top RAM", Actions.of("process.list", "Top RAM", "sortBy" to "memory", "limit" to 10), "memory", "#78909C"),
                    DashboardButton("sys_restart", "Restart", Actions.of("system.restart", "Restart", "delaySeconds" to 10), "restart_alt", "#FB8C00"),
                    DashboardButton("sys_sleep", "Sleep", Actions.of("system.sleep", "Sleep"), "bedtime", "#5C6BC0"),
                )),
            ),
            macros = listOf(Macro("gaming_mode", "Gaming mode", listOf(Actions.of("audio.set_profile", "Gaming audio", "profile" to "gaming"), gamingSetup))),
        )
    }
}
