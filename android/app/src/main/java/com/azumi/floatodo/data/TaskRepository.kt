package com.azumi.floatodo.data

import android.content.Context
import com.azumi.floatodo.reminder.ReminderScheduler
import com.azumi.floatodo.widget.TodoWidgetProvider
import kotlinx.coroutines.flow.Flow
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.util.UUID

class TaskRepository(
    private val context: Context,
    private val db: AppDatabase,
    private val prefs: PrefsStore
) {
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    var onLocalMutation: (() -> Unit)? = null

    fun observeIncomplete(): Flow<List<TaskEntity>> = db.taskDao().observeIncomplete()
    fun observeCompleted(): Flow<List<TaskEntity>> = db.taskDao().observeCompleted()
    fun observeTags(): Flow<List<TagEntity>> = db.tagDao().observeActive()
    fun observeTaskTags(): Flow<List<TaskTagCrossRef>> = db.tagDao().observeTaskTags()

    suspend fun getIncompleteOnce(): List<TaskEntity> = db.taskDao().getIncompleteOnce()

    suspend fun createTask(title: String, priority: Int = 2, deadlineEpochMs: Long? = null, tagIds: List<String> = emptyList()): TaskEntity {
        val now = System.currentTimeMillis()
        val id = UUID.randomUUID().toString()
        val config = ReminderConfig.forPriority(priority)
        val entity = TaskEntity(
            id = id,
            title = title.trim(),
            priority = priority.coerceIn(1, 3),
            deadlineEpochMs = deadlineEpochMs,
            reminderConfigJson = json.encodeToString(config),
            createdAtEpochMs = now,
            updatedAtEpochMs = now,
            version = 1
        )
        db.taskDao().upsert(entity)
        if (tagIds.isNotEmpty()) {
            db.tagDao().insertTaskTags(tagIds.distinct().map { TaskTagCrossRef(id, it) })
        }
        enqueueTaskOp(entity, tagIds, "upsert", null)
        notifyChanged(entity)
        return entity
    }

    suspend fun toggleComplete(taskId: String): TaskEntity? {
        val existing = db.taskDao().getById(taskId) ?: return null
        val now = System.currentTimeMillis()
        val updated = existing.copy(
            completedAtEpochMs = if (existing.completedAtEpochMs == null) now else null,
            updatedAtEpochMs = now,
            version = existing.version + 1
        )
        db.taskDao().upsert(updated)
        val tagIds = db.tagDao().getTagIdsForTask(taskId)
        enqueueTaskOp(updated, tagIds, "upsert", listOf("completedAtUtc"))
        notifyChanged(updated)
        return updated
    }

    suspend fun restoreTask(taskId: String) {
        val existing = db.taskDao().getById(taskId) ?: return
        val now = System.currentTimeMillis()
        val updated = existing.copy(completedAtEpochMs = null, updatedAtEpochMs = now, version = existing.version + 1)
        db.taskDao().upsert(updated)
        val tagIds = db.tagDao().getTagIdsForTask(taskId)
        enqueueTaskOp(updated, tagIds, "upsert", listOf("completedAtUtc"))
        notifyChanged(updated)
    }

    suspend fun cyclePriority(taskId: String) {
        val existing = db.taskDao().getById(taskId) ?: return
        val now = System.currentTimeMillis()
        val updated = existing.copy(
            priority = TaskLogic.nextPriority(existing.priority),
            updatedAtEpochMs = now,
            version = existing.version + 1
        )
        db.taskDao().upsert(updated)
        val tagIds = db.tagDao().getTagIdsForTask(taskId)
        enqueueTaskOp(updated, tagIds, "upsert", listOf("priority"))
        notifyChanged(updated)
    }

    suspend fun updateTask(
        taskId: String,
        title: String,
        priority: Int,
        deadlineEpochMs: Long?,
        tagIds: List<String>,
        notes: String? = null
    ) {
        val existing = db.taskDao().getById(taskId) ?: return
        val now = System.currentTimeMillis()
        val updated = existing.copy(
            title = title.trim(),
            notes = notes?.takeIf { it.isNotBlank() },
            priority = priority.coerceIn(1, 3),
            deadlineEpochMs = deadlineEpochMs,
            updatedAtEpochMs = now,
            version = existing.version + 1
        )
        db.taskDao().upsert(updated)
        db.tagDao().deleteTagsForTask(taskId)
        if (tagIds.isNotEmpty()) {
            db.tagDao().insertTaskTags(tagIds.distinct().map { TaskTagCrossRef(taskId, it) })
        }
        enqueueTaskOp(updated, tagIds, "upsert", null)
        notifyChanged(updated)
    }

    suspend fun snoozeTask(taskId: String, minutes: Int) {
        val existing = db.taskDao().getById(taskId) ?: return
        val cfg = runCatching { json.decodeFromString<ReminderConfig>(existing.reminderConfigJson) }
            .getOrElse { ReminderConfig.forPriority(existing.priority) }
        val updatedCfg = cfg.copy(snoozedUntilUtc = TaskLogic.isoFromEpochMs(System.currentTimeMillis() + minutes * 60_000L))
        val updated = existing.copy(
            reminderConfigJson = json.encodeToString(updatedCfg),
            updatedAtEpochMs = System.currentTimeMillis(),
            version = existing.version + 1
        )
        db.taskDao().upsert(updated)
        val tagIds = db.tagDao().getTagIdsForTask(taskId)
        enqueueTaskOp(updated, tagIds, "upsert", listOf("reminderConfig"))
        notifyChanged(updated)
    }

    suspend fun deleteTask(taskId: String) {
        val existing = db.taskDao().getById(taskId) ?: return
        val now = System.currentTimeMillis()
        val updated = existing.copy(deletedAtEpochMs = now, updatedAtEpochMs = now, version = existing.version + 1)
        db.taskDao().upsert(updated)
        val tagIds = db.tagDao().getTagIdsForTask(taskId)
        enqueueTaskOp(updated, tagIds, "delete", null)
        notifyChanged(updated)
    }

    suspend fun createTag(name: String, color: String): TagEntity {
        val now = System.currentTimeMillis()
        val tag = TagEntity(
            id = UUID.randomUUID().toString(),
            name = name.trim(),
            color = color,
            updatedAtEpochMs = now,
            version = 1
        )
        db.tagDao().upsert(tag)
        val dto = TagDto(tag.id, tag.name, tag.color, TaskLogic.isoFromEpochMs(now)!!, null, 1)
        db.syncOutboxDao().insert(
            PendingSyncOpEntity(
                entityType = "tag",
                entityId = tag.id,
                op = "upsert",
                payloadJson = json.encodeToString(dto),
                clientUpdatedAtEpochMs = now
            )
        )
        onLocalMutation?.invoke()
        return tag
    }

    suspend fun applyRemoteTask(dto: TaskDto) {
        val entity = TaskEntity(
            id = dto.id,
            title = dto.title,
            notes = dto.notes,
            priority = dto.priority.coerceIn(1, 3),
            deadlineEpochMs = TaskLogic.epochMsFromIso(dto.deadlineUtc),
            reminderConfigJson = json.encodeToString(dto.reminderConfig),
            completedAtEpochMs = TaskLogic.epochMsFromIso(dto.completedAtUtc),
            createdAtEpochMs = TaskLogic.epochMsFromIso(dto.createdAtUtc) ?: System.currentTimeMillis(),
            updatedAtEpochMs = TaskLogic.epochMsFromIso(dto.updatedAtUtc) ?: System.currentTimeMillis(),
            deletedAtEpochMs = TaskLogic.epochMsFromIso(dto.deletedAtUtc),
            version = dto.version
        )
        db.taskDao().upsert(entity)
        db.tagDao().deleteTagsForTask(dto.id)
        if (dto.tagIds.isNotEmpty()) {
            db.tagDao().insertTaskTags(dto.tagIds.distinct().map { TaskTagCrossRef(dto.id, it) })
        }
        ReminderScheduler.scheduleForTask(context, entity, prefs.repeatOverdueReminders)
    }

    suspend fun applyRemoteTag(dto: TagDto) {
        db.tagDao().upsert(
            TagEntity(
                id = dto.id,
                name = dto.name,
                color = dto.color,
                updatedAtEpochMs = TaskLogic.epochMsFromIso(dto.updatedAtUtc) ?: System.currentTimeMillis(),
                deletedAtEpochMs = TaskLogic.epochMsFromIso(dto.deletedAtUtc),
                version = dto.version
            )
        )
    }

    private suspend fun enqueueTaskOp(entity: TaskEntity, tagIds: List<String>, op: String, changedFields: List<String>?) {
        val cfg = runCatching { json.decodeFromString<ReminderConfig>(entity.reminderConfigJson) }
            .getOrElse { ReminderConfig.forPriority(entity.priority) }
        val dto = TaskDto(
            id = entity.id,
            title = entity.title,
            notes = entity.notes,
            priority = entity.priority,
            deadlineUtc = TaskLogic.isoFromEpochMs(entity.deadlineEpochMs),
            reminderConfig = cfg,
            tagIds = tagIds,
            completedAtUtc = TaskLogic.isoFromEpochMs(entity.completedAtEpochMs),
            createdAtUtc = TaskLogic.isoFromEpochMs(entity.createdAtEpochMs)!!,
            updatedAtUtc = TaskLogic.isoFromEpochMs(entity.updatedAtEpochMs)!!,
            deletedAtUtc = TaskLogic.isoFromEpochMs(entity.deletedAtEpochMs),
            version = entity.version
        )
        db.syncOutboxDao().insert(
            PendingSyncOpEntity(
                entityType = "task",
                entityId = entity.id,
                op = op,
                changedFieldsJson = changedFields?.let { json.encodeToString(it) },
                payloadJson = json.encodeToString(dto),
                clientUpdatedAtEpochMs = entity.updatedAtEpochMs
            )
        )
    }

    private fun notifyChanged(task: TaskEntity) {
        ReminderScheduler.scheduleForTask(context, task, prefs.repeatOverdueReminders)
        TodoWidgetProvider.requestUpdate(context)
        onLocalMutation?.invoke()
    }
}
