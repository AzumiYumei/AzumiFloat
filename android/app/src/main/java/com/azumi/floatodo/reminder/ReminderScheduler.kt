package com.azumi.floatodo.reminder

import android.app.AlarmManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.os.Build
import com.azumi.floatodo.data.ReminderConfig
import com.azumi.floatodo.data.TaskEntity
import com.azumi.floatodo.data.TaskLogic
import kotlinx.serialization.json.Json

object ReminderScheduler {
    private val json = Json { ignoreUnknownKeys = true }

    fun scheduleForTask(context: Context, task: TaskEntity, repeatOverdueEnabled: Boolean) {
        val alarmManager = context.getSystemService(AlarmManager::class.java) ?: return
        val requestCode = task.id.hashCode()
        val intent = Intent(context, ReminderReceiver::class.java).apply {
            putExtra(ReminderReceiver.EXTRA_TASK_ID, task.id)
            putExtra(ReminderReceiver.EXTRA_TASK_TITLE, task.title)
            putExtra(ReminderReceiver.EXTRA_TASK_PRIORITY, task.priority)
        }
        val pi = PendingIntent.getBroadcast(
            context,
            requestCode,
            intent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )

        if (task.deletedAtEpochMs != null || task.completedAtEpochMs != null || task.deadlineEpochMs == null) {
            alarmManager.cancel(pi)
            return
        }

        val config = runCatching { json.decodeFromString<ReminderConfig>(task.reminderConfigJson) }
            .getOrElse { ReminderConfig.forPriority(task.priority) }
        val triggerAt = TaskLogic.nextReminderEpochMs(
            deadlineEpochMs = task.deadlineEpochMs,
            config = config,
            nowEpochMs = System.currentTimeMillis(),
            repeatOverdueEnabled = repeatOverdueEnabled
        )

        if (triggerAt == null) {
            alarmManager.cancel(pi)
            return
        }

        val canExact = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            alarmManager.canScheduleExactAlarms()
        } else true

        if (canExact) {
            alarmManager.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, triggerAt, pi)
        } else {
            alarmManager.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, triggerAt, pi)
        }
    }
}
