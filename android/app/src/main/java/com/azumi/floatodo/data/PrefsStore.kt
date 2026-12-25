package com.azumi.floatodo.data

import android.content.Context
import java.util.UUID

class PrefsStore(context: Context) {
    private val prefs = context.getSharedPreferences("azumi_float_prefs", Context.MODE_PRIVATE)

    var serverUrl: String
        get() = prefs.getString("server_url", "http://10.0.2.2:5080") ?: "http://10.0.2.2:5080"
        set(value) = prefs.edit().putString("server_url", value.trim().trimEnd('/')).apply()

    var accessToken: String?
        get() = prefs.getString("access_token", null)
        set(value) = prefs.edit().putString("access_token", value).apply()

    var refreshToken: String?
        get() = prefs.getString("refresh_token", null)
        set(value) = prefs.edit().putString("refresh_token", value).apply()

    var username: String?
        get() = prefs.getString("username", null)
        set(value) = prefs.edit().putString("username", value).apply()

    var cursorSeq: Long
        get() = prefs.getLong("cursor_seq", 0L)
        set(value) = prefs.edit().putLong("cursor_seq", value).apply()

    var overlayEnabled: Boolean
        get() = prefs.getBoolean("overlay_enabled", false)
        set(value) = prefs.edit().putBoolean("overlay_enabled", value).apply()

    var repeatOverdueReminders: Boolean
        get() = prefs.getBoolean("repeat_overdue_reminders", true)
        set(value) = prefs.edit().putBoolean("repeat_overdue_reminders", value).apply()

    var overlayDockRight: Boolean
        get() = prefs.getBoolean("overlay_dock_right", true)
        set(value) = prefs.edit().putBoolean("overlay_dock_right", value).apply()

    var overlayY: Int
        get() = prefs.getInt("overlay_y", 360)
        set(value) = prefs.edit().putInt("overlay_y", value).apply()

    var hasPendingReminder: Boolean
        get() = prefs.getBoolean("has_pending_reminder", false)
        set(value) = prefs.edit().putBoolean("has_pending_reminder", value).apply()

    val deviceId: String
        get() {
            val existing = prefs.getString("device_id", null)
            if (!existing.isNullOrBlank()) return existing
            val generated = "android-${UUID.randomUUID().toString().take(12)}"
            prefs.edit().putString("device_id", generated).apply()
            return generated
        }

    val isLoggedIn: Boolean
        get() = !refreshToken.isNullOrBlank()

    fun clearAuth() {
        prefs.edit()
            .remove("access_token")
            .remove("refresh_token")
            .remove("username")
            .putLong("cursor_seq", 0L)
            .apply()
    }
}
