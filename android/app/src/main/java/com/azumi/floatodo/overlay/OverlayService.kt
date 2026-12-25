package com.azumi.floatodo.overlay

import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.graphics.PixelFormat
import android.os.IBinder
import android.provider.Settings
import android.view.Gravity
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.WindowManager
import android.widget.FrameLayout
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.ComposeView
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.app.NotificationCompat
import androidx.lifecycle.setViewTreeLifecycleOwner
import androidx.lifecycle.setViewTreeViewModelStoreOwner
import androidx.savedstate.setViewTreeSavedStateRegistryOwner
import com.azumi.floatodo.AzumiFloatApp
import com.azumi.floatodo.R
import com.azumi.floatodo.ui.AzumiColors
import com.azumi.floatodo.ui.AzumiFloatTheme
import com.azumi.floatodo.ui.MainActivity
import com.azumi.floatodo.ui.TodoScreen
import kotlin.math.roundToInt

class OverlayService : Service() {
    private lateinit var windowManager: WindowManager
    private lateinit var app: AzumiFloatApp
    private var containerView: FrameLayout? = null
    private var composeView: ComposeView? = null
    private var lifecycleOwner: OverlayLifecycleOwner? = null
    private var layoutParams: WindowManager.LayoutParams? = null
    private var isExpanded by mutableStateOf(false)

    override fun onCreate() {
        super.onCreate()
        app = application as AzumiFloatApp
        windowManager = getSystemService(WindowManager::class.java)
        startForegroundNotification()
        if (Settings.canDrawOverlays(this)) {
            attachOverlay()
        } else {
            stopSelf()
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopSelf()
            return START_NOT_STICKY
        }
        return START_STICKY
    }

    private fun startForegroundNotification() {
        val openPi = PendingIntent.getActivity(
            this, 100, Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val stopIntent = Intent(this, OverlayService::class.java).apply { action = ACTION_STOP }
        val stopPi = PendingIntent.getService(
            this, 101, stopIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val notif = NotificationCompat.Builder(this, AzumiFloatApp.CHANNEL_OVERLAY)
            .setSmallIcon(R.drawable.ic_notif)
            .setContentTitle("Azumi Float 悬浮窗运行中")
            .setContentText("点击屏幕边缘浮标即可展开待办")
            .setContentIntent(openPi)
            .addAction(0, "关闭浮窗", stopPi)
            .setOngoing(true)
            .build()
        startForeground(1001, notif)
    }

    private fun createLayoutParams(expanded: Boolean): WindowManager.LayoutParams {
        val metrics = resources.displayMetrics
        return if (expanded) {
            WindowManager.LayoutParams(
                (metrics.widthPixels * 0.9f).roundToInt(),
                WindowManager.LayoutParams.WRAP_CONTENT,
                WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL or WindowManager.LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH,
                PixelFormat.TRANSLUCENT
            ).apply {
                gravity = Gravity.CENTER
                softInputMode = WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE
            }
        } else {
            WindowManager.LayoutParams(
                WindowManager.LayoutParams.WRAP_CONTENT,
                WindowManager.LayoutParams.WRAP_CONTENT,
                WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
                PixelFormat.TRANSLUCENT
            ).apply {
                gravity = (if (app.prefs.overlayDockRight) Gravity.END else Gravity.START) or Gravity.TOP
                x = 0
                y = app.prefs.overlayY
            }
        }
    }

    private fun setExpandedState(expand: Boolean) {
        isExpanded = expand
        if (expand) app.prefs.hasPendingReminder = false
        val lp = createLayoutParams(expand)
        layoutParams = lp
        containerView?.let { windowManager.updateViewLayout(it, lp) }
    }

    private fun attachOverlay() {
        val owner = OverlayLifecycleOwner().also { it.onCreate() }
        lifecycleOwner = owner
        val lp = createLayoutParams(expanded = false)
        layoutParams = lp

        val root = object : FrameLayout(this) {
            override fun dispatchTouchEvent(ev: MotionEvent): Boolean {
                if (isExpanded && ev.action == MotionEvent.ACTION_OUTSIDE) {
                    setExpandedState(false)
                    return true
                }
                return super.dispatchTouchEvent(ev)
            }

            override fun dispatchKeyEvent(event: KeyEvent): Boolean {
                if (isExpanded && event.keyCode == KeyEvent.KEYCODE_BACK && event.action == KeyEvent.ACTION_UP) {
                    setExpandedState(false)
                    return true
                }
                return super.dispatchKeyEvent(event)
            }
        }
        root.setViewTreeLifecycleOwner(owner)
        root.setViewTreeViewModelStoreOwner(owner)
        root.setViewTreeSavedStateRegistryOwner(owner)

        val view = ComposeView(this).apply {
            setViewTreeLifecycleOwner(owner)
            setViewTreeViewModelStoreOwner(owner)
            setViewTreeSavedStateRegistryOwner(owner)
            setContent {
                AzumiFloatTheme {
                    val incomplete by app.repository.observeIncomplete().collectAsState(initial = emptyList())
                    if (!isExpanded) {
                        // Docked edge pill
                        Box(
                            modifier = Modifier
                                .pointerInput(Unit) {
                                    detectTapGestures { setExpandedState(true) }
                                }
                                .pointerInput(Unit) {
                                    detectDragGestures(
                                        onDragEnd = {
                                            val current = this@OverlayService.layoutParams ?: return@detectDragGestures
                                            app.prefs.overlayY = current.y
                                            app.prefs.overlayDockRight = (current.gravity and Gravity.END) == Gravity.END
                                        }
                                    ) { change, dragAmount ->
                                        change.consume()
                                        val current = this@OverlayService.layoutParams ?: return@detectDragGestures
                                        current.y = (current.y + dragAmount.y.roundToInt()).coerceAtLeast(80)
                                        windowManager.updateViewLayout(this@apply, current)
                                    }
                                }
                                .clip(RoundedCornerShape(10.dp))
                                .background(AzumiColors.BgPrimary.copy(alpha = 0.94f))
                                .border(1.dp, AzumiColors.Border, RoundedCornerShape(10.dp))
                                .width(42.dp)
                                .padding(vertical = 10.dp),
                            contentAlignment = Alignment.Center
                        ) {
                            Column(
                                horizontalAlignment = Alignment.CenterHorizontally,
                                verticalArrangement = Arrangement.spacedBy(3.dp)
                            ) {
                                if (app.prefs.hasPendingReminder) {
                                    Box(
                                        modifier = Modifier
                                            .size(6.dp)
                                            .clip(CircleShape)
                                            .background(AzumiColors.PriorityHigh)
                                    )
                                }
                                Text(
                                    text = if (incomplete.size > 99) "99+" else incomplete.size.toString(),
                                    color = AzumiColors.TextPrimary,
                                    fontSize = 15.sp,
                                    fontWeight = FontWeight.SemiBold
                                )
                                Text(
                                    text = "待办",
                                    color = AzumiColors.TextSecondary,
                                    fontSize = 9.sp
                                )
                            }
                        }
                    } else {
                        Box(
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 260.dp, max = 560.dp)
                                .clip(RoundedCornerShape(12.dp))
                                .background(AzumiColors.BgPrimary.copy(alpha = 0.97f))
                                .border(1.dp, AzumiColors.Border, RoundedCornerShape(12.dp))
                        ) {
                            TodoScreen(
                                app = app,
                                isOverlayMode = true,
                                onCollapseOverlay = { setExpandedState(false) },
                                onToggleOverlayService = {}
                            )
                        }
                    }
                }
            }
        }

        root.addView(view)
        composeView = view
        containerView = root
        windowManager.addView(root, lp)
    }

    override fun onDestroy() {
        containerView?.let {
            runCatching { windowManager.removeView(it) }
        }
        containerView = null
        composeView = null
        lifecycleOwner?.onDestroy()
        lifecycleOwner = null
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    companion object {
        private const val ACTION_STOP = "com.azumi.floatodo.OVERLAY_STOP"

        fun start(context: Context) {
            val intent = Intent(context, OverlayService::class.java)
            context.startForegroundService(intent)
        }

        fun stop(context: Context) {
            val intent = Intent(context, OverlayService::class.java)
            context.stopService(intent)
        }
    }
}
