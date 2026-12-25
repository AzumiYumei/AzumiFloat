package com.azumi.floatodo.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.view.View
import android.widget.RemoteViews
import com.azumi.floatodo.AzumiFloatApp
import com.azumi.floatodo.R
import com.azumi.floatodo.data.TaskLogic
import com.azumi.floatodo.ui.MainActivity
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch

class TodoWidgetProvider : AppWidgetProvider() {
    override fun onUpdate(context: Context, appWidgetManager: AppWidgetManager, appWidgetIds: IntArray) {
        val pendingResult = goAsync()
        CoroutineScope(Dispatchers.IO).launch {
            try {
                val app = context.applicationContext as AzumiFloatApp
                val tasks = app.repository.getIncompleteOnce()
                val now = System.currentTimeMillis()
                val itemIds = intArrayOf(
                    R.id.widget_item_1,
                    R.id.widget_item_2,
                    R.id.widget_item_3,
                    R.id.widget_item_4
                )

                for (widgetId in appWidgetIds) {
                    val views = RemoteViews(context.packageName, R.layout.widget_todo)
                    views.setTextViewText(R.id.widget_header, "待办 ${tasks.size}")

                    val openIntent = Intent(context, MainActivity::class.java)
                    val pi = PendingIntent.getActivity(
                        context, 0, openIntent,
                        PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
                    )
                    views.setOnClickPendingIntent(R.id.widget_root, pi)

                    itemIds.forEachIndexed { idx, viewId ->
                        val task = tasks.getOrNull(idx)
                        if (task == null) {
                            views.setViewVisibility(viewId, if (idx == 0 && tasks.isEmpty()) View.VISIBLE else View.GONE)
                            if (idx == 0 && tasks.isEmpty()) {
                                views.setTextViewText(viewId, context.getString(R.string.widget_empty))
                            }
                        } else {
                            views.setViewVisibility(viewId, View.VISIBLE)
                            val dot = when (task.priority) {
                                3 -> "●"
                                2 -> "●"
                                else -> "○"
                            }
                            val dl = task.deadlineEpochMs?.let { " · ${TaskLogic.formatDeadline(it, now)}" } ?: ""
                            views.setTextViewText(viewId, "$dot ${task.title}$dl")
                        }
                    }

                    appWidgetManager.updateAppWidget(widgetId, views)
                }
            } finally {
                pendingResult.finish()
            }
        }
    }

    companion object {
        fun requestUpdate(context: Context) {
            val manager = AppWidgetManager.getInstance(context)
            val ids = manager.getAppWidgetIds(ComponentName(context, TodoWidgetProvider::class.java))
            if (ids.isEmpty()) return
            val intent = Intent(context, TodoWidgetProvider::class.java).apply {
                action = AppWidgetManager.ACTION_APPWIDGET_UPDATE
                putExtra(AppWidgetManager.EXTRA_APPWIDGET_IDS, ids)
            }
            context.sendBroadcast(intent)
        }
    }
}
