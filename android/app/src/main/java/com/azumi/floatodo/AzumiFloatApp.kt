package com.azumi.floatodo

import android.app.Application
import android.app.NotificationChannel
import android.app.NotificationManager
import com.azumi.floatodo.data.AppDatabase
import com.azumi.floatodo.data.PrefsStore
import com.azumi.floatodo.data.SyncEngine
import com.azumi.floatodo.data.TaskRepository

class AzumiFloatApp : Application() {
    lateinit var database: AppDatabase
        private set
    lateinit var prefs: PrefsStore
        private set
    lateinit var repository: TaskRepository
        private set
    lateinit var syncEngine: SyncEngine
        private set

    override fun onCreate() {
        super.onCreate()
        createNotificationChannels()

        database = AppDatabase.get(this)
        prefs = PrefsStore(this)
        repository = TaskRepository(this, database, prefs)
        syncEngine = SyncEngine(this, database, repository, prefs)
        syncEngine.start()
    }

    private fun createNotificationChannels() {
        val nm = getSystemService(NotificationManager::class.java) ?: return
        nm.createNotificationChannel(
            NotificationChannel(
                CHANNEL_OVERLAY,
                "常驻悬浮窗服务",
                NotificationManager.IMPORTANCE_LOW
            ).apply {
                description = "保持 Azumi Float 桌面边缘浮窗运行"
                setShowBadge(false)
            }
        )
        nm.createNotificationChannel(
            NotificationChannel(
                CHANNEL_REMINDERS,
                "待办到期提醒",
                NotificationManager.IMPORTANCE_HIGH
            ).apply {
                description = "任务提前提醒、到期提醒与逾期重复提醒"
            }
        )
    }

    companion object {
        const val CHANNEL_OVERLAY = "azumi_overlay_channel"
        const val CHANNEL_REMINDERS = "azumi_reminders_channel"
    }
}
