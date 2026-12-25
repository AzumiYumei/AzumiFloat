package com.azumi.floatodo.data

import androidx.room.Dao
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.Query
import kotlinx.coroutines.flow.Flow

@Dao
interface TaskDao {
    @Query(
        """
        SELECT * FROM tasks
        WHERE completedAtEpochMs IS NULL AND deletedAtEpochMs IS NULL
        ORDER BY priority DESC,
                 deadlineEpochMs IS NULL ASC,
                 deadlineEpochMs ASC,
                 createdAtEpochMs ASC,
                 id ASC
        """
    )
    fun observeIncomplete(): Flow<List<TaskEntity>>

    @Query(
        """
        SELECT * FROM tasks
        WHERE completedAtEpochMs IS NULL AND deletedAtEpochMs IS NULL
        ORDER BY priority DESC,
                 deadlineEpochMs IS NULL ASC,
                 deadlineEpochMs ASC,
                 createdAtEpochMs ASC,
                 id ASC
        """
    )
    suspend fun getIncompleteOnce(): List<TaskEntity>

    @Query(
        """
        SELECT * FROM tasks
        WHERE completedAtEpochMs IS NOT NULL AND deletedAtEpochMs IS NULL
        ORDER BY completedAtEpochMs DESC
        LIMIT 50
        """
    )
    fun observeCompleted(): Flow<List<TaskEntity>>

    @Query("SELECT * FROM tasks WHERE id = :id LIMIT 1")
    suspend fun getById(id: String): TaskEntity?

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun upsert(task: TaskEntity)

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun upsertAll(tasks: List<TaskEntity>)
}

@Dao
interface TagDao {
    @Query("SELECT * FROM tags WHERE deletedAtEpochMs IS NULL ORDER BY name ASC")
    fun observeActive(): Flow<List<TagEntity>>

    @Query("SELECT * FROM tags WHERE deletedAtEpochMs IS NULL ORDER BY name ASC")
    suspend fun getActiveOnce(): List<TagEntity>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun upsert(tag: TagEntity)

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun upsertAll(tags: List<TagEntity>)

    @Query("SELECT * FROM task_tags")
    fun observeTaskTags(): Flow<List<TaskTagCrossRef>>

    @Query("SELECT tagId FROM task_tags WHERE taskId = :taskId")
    suspend fun getTagIdsForTask(taskId: String): List<String>

    @Query("DELETE FROM task_tags WHERE taskId = :taskId")
    suspend fun deleteTagsForTask(taskId: String)

    @Insert(onConflict = OnConflictStrategy.IGNORE)
    suspend fun insertTaskTags(refs: List<TaskTagCrossRef>)
}

@Dao
interface SyncOutboxDao {
    @Query("SELECT * FROM pending_sync_ops ORDER BY id ASC")
    suspend fun getAll(): List<PendingSyncOpEntity>

    @Query("SELECT COUNT(*) FROM pending_sync_ops")
    suspend fun count(): Int

    @Insert
    suspend fun insert(op: PendingSyncOpEntity)

    @Query("DELETE FROM pending_sync_ops WHERE id <= :maxId")
    suspend fun deleteUpTo(maxId: Long)
}
