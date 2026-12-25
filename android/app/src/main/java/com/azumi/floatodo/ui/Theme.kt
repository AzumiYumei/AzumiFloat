package com.azumi.floatodo.ui

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color

object AzumiColors {
    val BgPrimary = Color(0xFF17191C)
    val BgSecondary = Color(0xFF22252A)
    val BgHover = Color(0xFF2A2E35)
    val Border = Color(0xFF30343B)
    val TextPrimary = Color(0xFFE1E4EA)
    val TextSecondary = Color(0xFF9298A3)
    val PriorityHigh = Color(0xFFD47A79)
    val PriorityMedium = Color(0xFFC6A66C)
    val PriorityLow = Color(0xFF727D8B)
    val SyncOnline = Color(0xFF6DA982)

    fun forPriority(priority: Int): Color = when (priority) {
        3 -> PriorityHigh
        2 -> PriorityMedium
        else -> PriorityLow
    }

    fun parseHex(hex: String): Color =
        runCatching { Color(android.graphics.Color.parseColor(hex)) }.getOrDefault(PriorityLow)
}

private val AzumiDarkScheme = darkColorScheme(
    background = AzumiColors.BgPrimary,
    surface = AzumiColors.BgSecondary,
    primary = AzumiColors.PriorityHigh,
    onPrimary = AzumiColors.BgPrimary,
    onBackground = AzumiColors.TextPrimary,
    onSurface = AzumiColors.TextPrimary,
    outline = AzumiColors.Border
)

@Composable
fun AzumiFloatTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = AzumiDarkScheme,
        content = content
    )
}
