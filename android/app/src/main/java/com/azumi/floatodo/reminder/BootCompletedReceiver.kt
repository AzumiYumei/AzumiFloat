package com.azumi.floatodo.reminder

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.provider.Settings
import com.azumi.floatodo.AzumiFloatApp
import com.azumi.floatodo.overlay.OverlayService
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch

class BootCompletedReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != Intent.ACTION_BOOT_COMPLETED &&
            intent.action != Intent.ACTION_MY_PACKAGE_REPLACED
        ) {
            return
        }

        val app = context.applicationContext as AzumiFloatApp
        if (app.prefs.overlayEnabled && Settings.canDrawOverlays(context)) {
            OverlayService.start(context)
        }

        val pendingResult = goAsync()
        CoroutineScope(Dispatchers.IO).launch {
            try {
                val tasks = app.repository.getIncompleteOnce()
                tasks.forEach { task ->
                    ReminderScheduler.scheduleForTask(context, task, app.prefs.repeatOverdueReminders)
                }
            } finally {
                pendingResult.finish()
            }
        }
    }
}
