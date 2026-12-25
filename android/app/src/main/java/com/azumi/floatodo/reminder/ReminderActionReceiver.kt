package com.azumi.floatodo.reminder

import android.app.NotificationManager
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import com.azumi.floatodo.AzumiFloatApp
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch

class ReminderActionReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val taskId = intent.getStringExtra(ReminderReceiver.EXTRA_TASK_ID) ?: return
        val app = context.applicationContext as AzumiFloatApp
        val nm = context.getSystemService(NotificationManager::class.java)
        nm?.cancel(taskId.hashCode())

        val pendingResult = goAsync()
        CoroutineScope(Dispatchers.IO).launch {
            try {
                when (intent.action) {
                    ACTION_COMPLETE -> app.repository.toggleComplete(taskId)
                    ACTION_SNOOZE -> app.repository.snoozeTask(taskId, 10)
                }
            } finally {
                pendingResult.finish()
            }
        }
    }

    companion object {
        const val ACTION_COMPLETE = "com.azumi.floatodo.ACTION_COMPLETE"
        const val ACTION_SNOOZE = "com.azumi.floatodo.ACTION_SNOOZE"
    }
}
