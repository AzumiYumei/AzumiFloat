package com.azumi.floatodo

import com.azumi.floatodo.data.ReminderConfig
import com.azumi.floatodo.data.TaskEntity
import com.azumi.floatodo.data.TaskLogic
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class TaskSortingAndReminderTest {

    @Test
    fun sortIncomplete_ordersByPriorityDescDeadlineAscNullsLast() {
        val now = 1_700_000_000_000L
        val tasks = listOf(
            TaskEntity(id = "low-1", title = "Low", priority = 1, deadlineEpochMs = now + 1000, createdAtEpochMs = 1),
            TaskEntity(id = "high-null", title = "High Null", priority = 3, deadlineEpochMs = null, createdAtEpochMs = 2),
            TaskEntity(id = "high-later", title = "High Later", priority = 3, deadlineEpochMs = now + 5000, createdAtEpochMs = 3),
            TaskEntity(id = "high-overdue", title = "High Overdue", priority = 3, deadlineEpochMs = now - 5000, createdAtEpochMs = 4),
            TaskEntity(id = "med-early", title = "Med Early", priority = 2, deadlineEpochMs = now + 100, createdAtEpochMs = 5),
            TaskEntity(id = "done-high", title = "Done", priority = 3, completedAtEpochMs = now, createdAtEpochMs = 6)
        )

        val sorted = TaskLogic.sortIncomplete(tasks).map { it.id }
        assertEquals(
            listOf("high-overdue", "high-later", "high-null", "med-early", "low-1"),
            sorted
        )
    }

    @Test
    fun defaultReminderConfig_matchesSpec() {
        val high = ReminderConfig.forPriority(3)
        assertEquals(listOf(1440, 60, 10), high.leadMinutes)
        assertEquals(30, high.repeatOverdueMinutes)

        val med = ReminderConfig.forPriority(2)
        assertEquals(listOf(60, 10), med.leadMinutes)
        assertEquals(120, med.repeatOverdueMinutes)

        val low = ReminderConfig.forPriority(1)
        assertEquals(listOf(30), low.leadMinutes)
        assertNull(low.repeatOverdueMinutes)
    }

    @Test
    fun nextReminderEpochMs_returnsLeadTimeOrDueOrOverdueRepeat() {
        val now = 1_700_000_000_000L
        val deadline = now + 2 * 3600_000L // 2h from now
        val next = TaskLogic.nextReminderEpochMs(deadline, ReminderConfig.forPriority(2), now, true)
        assertNotNull(next)
        assertEquals(deadline - 60 * 60_000L, next)

        val overdueNext = TaskLogic.nextReminderEpochMs(now - 10_000L, ReminderConfig.forPriority(3), now, true)
        assertNotNull(overdueNext)
        assertTrue(overdueNext!! >= now + 29 * 60_000L)
    }
}
