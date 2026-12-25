package com.azumi.floatodo.data

import kotlinx.serialization.Serializable
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.roundToInt

@Serializable
data class ReminderConfig(
    val enabled: Boolean = true,
    val leadMinutes: List<Int> = listOf(60, 10),
    val repeatOverdueMinutes: Int? = 120,
    val lastRemindedAtUtc: String? = null,
    val snoozedUntilUtc: String? = null,
    val firedLeadMinutes: List<Int> = emptyList(),
    val dueReminderFired: Boolean = false
) {
    companion object {
        fun forPriority(priority: Int): ReminderConfig = when (priority) {
            3 -> ReminderConfig(true, listOf(1440, 60, 10), 30)
            2 -> ReminderConfig(true, listOf(60, 10), 120)
            else -> ReminderConfig(true, listOf(30), null)
        }
    }
}

object TaskLogic {
    private val hmFmt = DateTimeFormatter.ofPattern("HH:mm")
    private val mdHmFmt = DateTimeFormatter.ofPattern("MM/dd HH:mm")
    private val ymdHmFmt = DateTimeFormatter.ofPattern("yyyy/MM/dd HH:mm")

    val taskComparator: Comparator<TaskEntity> = Comparator { a, b ->
        val prio = b.priority.compareTo(a.priority)
        if (prio != 0) return@Comparator prio

        val aHas = a.deadlineEpochMs != null
        val bHas = b.deadlineEpochMs != null
        if (aHas != bHas) return@Comparator if (aHas) -1 else 1

        if (aHas && bHas) {
            val d = a.deadlineEpochMs!!.compareTo(b.deadlineEpochMs!!)
            if (d != 0) return@Comparator d
        }

        val c = a.createdAtEpochMs.compareTo(b.createdAtEpochMs)
        if (c != 0) return@Comparator c

        a.id.compareTo(b.id)
    }

    fun sortIncomplete(tasks: List<TaskEntity>): List<TaskEntity> =
        tasks.filter { it.deletedAtEpochMs == null && it.completedAtEpochMs == null }
            .sortedWith(taskComparator)

    fun priorityLabel(priority: Int): String = when (priority) {
        3 -> "高"
        2 -> "中"
        else -> "低"
    }

    fun nextPriority(priority: Int): Int = when (priority) {
        1 -> 2
        2 -> 3
        else -> 1
    }

    fun nextReminderEpochMs(
        deadlineEpochMs: Long,
        config: ReminderConfig,
        nowEpochMs: Long,
        repeatOverdueEnabled: Boolean
    ): Long? {
        if (!config.enabled) return null
        val snoozeMs = config.snoozedUntilUtc?.let { runCatching { Instant.parse(it).toEpochMilli() }.getOrNull() }
        if (snoozeMs != null && snoozeMs > nowEpochMs) {
            return snoozeMs
        }

        val upcomingLeads = config.leadMinutes
            .filter { it > 0 && !config.firedLeadMinutes.contains(it) }
            .sortedDescending()
            .map { deadlineEpochMs - it * 60_000L }
            .filter { it > nowEpochMs }

        if (upcomingLeads.isNotEmpty()) return upcomingLeads.first()
        if (deadlineEpochMs > nowEpochMs) return deadlineEpochMs
        if (repeatOverdueEnabled && (config.repeatOverdueMinutes ?: 0) > 0) {
            return nowEpochMs + (config.repeatOverdueMinutes!! * 60_000L)
        }
        return null
    }

    fun isOverdue(deadlineEpochMs: Long?, nowEpochMs: Long): Boolean =
        deadlineEpochMs != null && deadlineEpochMs <= nowEpochMs

    fun isDueSoon(deadlineEpochMs: Long?, nowEpochMs: Long): Boolean =
        deadlineEpochMs != null && deadlineEpochMs > nowEpochMs && (deadlineEpochMs - nowEpochMs) <= 2 * 3600_000L

    fun formatDeadline(deadlineEpochMs: Long?, nowEpochMs: Long, zoneId: ZoneId = ZoneId.systemDefault()): String {
        if (deadlineEpochMs == null) return "无截止时间"
        val diff = deadlineEpochMs - nowEpochMs
        if (diff < 0) return "已逾期 ${formatDuration(abs(diff))}"

        val dl = Instant.ofEpochMilli(deadlineEpochMs).atZone(zoneId)
        val nowDate = Instant.ofEpochMilli(nowEpochMs).atZone(zoneId).toLocalDate()
        return when (dl.toLocalDate()) {
            nowDate -> "今天 ${dl.format(hmFmt)}"
            nowDate.plusDays(1) -> "明天 ${dl.format(hmFmt)}"
            else -> if (dl.year == nowDate.year) dl.format(mdHmFmt) else dl.format(ymdHmFmt)
        }
    }

    fun formatDuration(ms: Long): String {
        val totalMinutes = ms / 60_000.0
        if (totalMinutes < 1.0) return "不到 1 分钟"
        if (totalMinutes < 60.0) return "${max(1, totalMinutes.roundToInt())} 分钟"
        val totalHours = (totalMinutes / 60.0).toLong()
        if (totalHours < 24) {
            val mins = (totalMinutes % 60.0).toLong()
            return if (mins == 0L) "${totalHours} 小时" else "${totalHours} 小时 ${mins} 分"
        }
        val days = totalHours / 24
        val remHours = totalHours % 24
        return if (remHours == 0L) "${days} 天" else "${days} 天 ${remHours} 小时"
    }

    fun isoFromEpochMs(epochMs: Long?): String? =
        epochMs?.let { Instant.ofEpochMilli(it).toString() }

    fun epochMsFromIso(iso: String?): Long? =
        iso?.let { runCatching { Instant.parse(it).toEpochMilli() }.getOrNull() }
}
