package com.azumi.floatodo.data

import androidx.room.Entity
import androidx.room.Index
import androidx.room.PrimaryKey

@Entity(
    tableName = "tasks",
    indices = [Index(value = ["completedAtEpochMs", "deletedAtEpochMs"])]
)
data class TaskEntity(
    @PrimaryKey val id: String,
    val title: String,
    val notes: String? = null,
    val priority: Int = 2, // 1=Low, 2=Medium, 3=High
    val deadlineEpochMs: Long? = null,
    val reminderConfigJson: String = "{}",
    val completedAtEpochMs: Long? = null,
    val createdAtEpochMs: Long = System.currentTimeMillis(),
    val updatedAtEpochMs: Long = System.currentTimeMillis(),
    val deletedAtEpochMs: Long? = null,
    val version: Int = 1
)

@Entity(tableName = "tags")
data class TagEntity(
    @PrimaryKey val id: String,
    val name: String,
    val color: String = "#727D8B",
    val updatedAtEpochMs: Long = System.currentTimeMillis(),
    val deletedAtEpochMs: Long? = null,
    val version: Int = 1
)

@Entity(
    tableName = "task_tags",
    primaryKeys = ["taskId", "tagId"],
    indices = [Index(value = ["tagId"])]
)
data class TaskTagCrossRef(
    val taskId: String,
    val tagId: String
)

@Entity(tableName = "pending_sync_ops")
data class PendingSyncOpEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val entityType: String,
    val entityId: String,
    val op: String, // "upsert" | "delete"
    val changedFieldsJson: String? = null,
    val payloadJson: String? = null,
    val clientUpdatedAtEpochMs: Long = System.currentTimeMillis()
)
