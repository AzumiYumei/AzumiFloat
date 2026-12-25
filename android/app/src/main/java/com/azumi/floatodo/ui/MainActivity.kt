package com.azumi.floatodo.ui

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import com.azumi.floatodo.AzumiFloatApp
import com.azumi.floatodo.overlay.OverlayService

class MainActivity : ComponentActivity() {
    private var hasOverlayPermission by mutableStateOf(false)
    private var overlayActive by mutableStateOf(false)

    private val notificationPermLauncher =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val app = application as AzumiFloatApp

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS)
                != PackageManager.PERMISSION_GRANTED
            ) {
                notificationPermLauncher.launch(Manifest.permission.POST_NOTIFICATIONS)
            }
        }

        hasOverlayPermission = Settings.canDrawOverlays(this)
        overlayActive = app.prefs.overlayEnabled && hasOverlayPermission

        setContent {
            AzumiFloatTheme {
                TodoScreen(
                    app = app,
                    isOverlayMode = false,
                    overlayActive = overlayActive,
                    hasOverlayPermission = hasOverlayPermission,
                    onRequestOverlayPermission = {
                        val intent = Intent(
                            Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                            Uri.parse("package:$packageName")
                        )
                        startActivity(intent)
                    },
                    onToggleOverlayService = { enable ->
                        if (enable) {
                            if (!Settings.canDrawOverlays(this)) {
                                startActivity(
                                    Intent(
                                        Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                                        Uri.parse("package:$packageName")
                                    )
                                )
                            } else {
                                app.prefs.overlayEnabled = true
                                overlayActive = true
                                OverlayService.start(this)
                            }
                        } else {
                            app.prefs.overlayEnabled = false
                            overlayActive = false
                            OverlayService.stop(this)
                        }
                    }
                )
            }
        }
    }

    override fun onResume() {
        super.onResume()
        val app = application as AzumiFloatApp
        hasOverlayPermission = Settings.canDrawOverlays(this)
        overlayActive = app.prefs.overlayEnabled && hasOverlayPermission
    }
}
