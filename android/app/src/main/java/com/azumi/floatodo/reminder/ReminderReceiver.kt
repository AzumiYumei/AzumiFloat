package com.azumi.floatodo.reminder

import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import androidx.core.app.NotificationCompat
import com.azumi.floatodo.AzumiFloatApp
import com.azumi.floatodo.R
import com.azumi.floatodo.data.TaskLogic
import com.azumi.floatodo.ui.MainActivity
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch

class ReminderReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val taskId = intent.getStringExtra(EXTRA_TASK_ID) ?: return
        val title = intent.getStringExtra(EXTRA_TASK_TITLE) ?: "待办提醒"
        val priority = intent.getIntExtra(EXTRA_TASK_PRIORITY, 2)

        val app = context.applicationContext as AzumiFloatApp
        app.prefs.hasPendingReminder = true

        val openIntent = Intent(context, MainActivity::class.java).apply {
            flags = Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP
        }
        val openPi = PendingIntent.getActivity(
            context, taskId.hashCode(), openIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )

        val completeIntent = Intent(context, ReminderActionReceiver::class.java).apply {
            action = ReminderActionReceiver.ACTION_COMPLETE
            putExtra(EXTRA_TASK_ID, taskId)
        }
        val completePi = PendingIntent.getBroadcast(
            context, taskId.hashCode() + 1, completeIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )

        val snoozeIntent = Intent(context, ReminderActionReceiver::class.java).apply {
            action = ReminderActionReceiver.ACTION_SNOOZE
            putExtra(EXTRA_TASK_ID, taskId)
        }
        val snoozePi = PendingIntent.getBroadcast(
            context, taskId.hashCode() + 2, snoozeIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )

        val notif = NotificationCompat.Builder(context, AzumiFloatApp.CHANNEL_REMINDERS)
            .setSmallIcon(R.drawable.ic_notif)
            .setContentTitle(title)
            .setContentText("${TaskLogic.priorityLabel(priority)}优先级 · 待办即将到期或已逾期")
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setAutoCancel(true)
            .setContentIntent(openPi)
            .addAction(0, "标记完成", completePi)
            .addAction(0, "稍后10分钟", snoozePi)
            .build()

        val nm = context.getSystemService(NotificationManager::class.java)
        nm?.notify(taskId.hashCode(), notif)

        // Reschedule repeat if overdue
        val pendingResult = goAsync()
        CoroutineScope(Dispatchers.IO).launch {
            try {
                val task = app.database.taskDao().getById(taskId)
                if (task != null) {
                    ReminderScheduler.scheduleForTask(context, task, app.prefs.repeatOverdueReminders)
                }
            } finally {
                pendingResult.finish()
            }
        }
    }

    companion object {
        const val EXTRA_TASK_ID = "extra_task_id"
        const val EXTRA_TASK_TITLE = "extra_task_title"
        const val EXTRA_TASK_PRIORITY = "extra_task_priority"
    }
}
