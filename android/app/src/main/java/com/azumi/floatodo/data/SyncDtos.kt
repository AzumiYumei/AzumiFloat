package com.azumi.floatodo.data

import kotlinx.serialization.Serializable

@Serializable
data class TaskDto(
    val id: String,
    val title: String,
    val notes: String? = null,
    val priority: Int = 2,
    val deadlineUtc: String? = null,
    val reminderConfig: ReminderConfig = ReminderConfig.forPriority(2),
    val tagIds: List<String> = emptyList(),
    val completedAtUtc: String? = null,
    val createdAtUtc: String,
    val updatedAtUtc: String,
    val deletedAtUtc: String? = null,
    val version: Int = 1
)

@Serializable
data class TagDto(
    val id: String,
    val name: String,
    val color: String = "#727D8B",
    val updatedAtUtc: String,
    val deletedAtUtc: String? = null,
    val version: Int = 1
)

@Serializable
data class UserSettingsDto(
    val repeatOverdueReminders: Boolean = true,
    val forceExpandOnReminder: Boolean = false,
    val compactTaskCount: Int = 3,
    val updatedAtUtc: String,
    val version: Int = 1
)

@Serializable
data class AuthRequest(
    val username: String,
    val password: String,
    val deviceId: String,
    val deviceName: String,
    val platform: String = "android"
)

@Serializable
data class RefreshRequest(
    val refreshToken: String,
    val deviceId: String
)

@Serializable
data class UserInfoDto(
    val id: String,
    val username: String
)

@Serializable
data class AuthResponse(
    val accessToken: String,
    val refreshToken: String,
    val expiresAtUtc: String,
    val user: UserInfoDto
)

@Serializable
data class SyncMutationDto(
    val entityType: String,
    val entityId: String,
    val op: String,
    val clientUpdatedAtUtc: String,
    val changedFields: List<String>? = null,
    val task: TaskDto? = null,
    val tag: TagDto? = null,
    val settings: UserSettingsDto? = null
)

@Serializable
data class SyncPushRequest(
    val deviceId: String,
    val mutations: List<SyncMutationDto>
)

@Serializable
data class SyncChangeDto(
    val seq: Long,
    val entityType: String,
    val entityId: String,
    val op: String,
    val changedAtUtc: String,
    val originDeviceId: String? = null,
    val task: TaskDto? = null,
    val tag: TagDto? = null,
    val settings: UserSettingsDto? = null
)

@Serializable
data class SyncPullResponse(
    val cursorSeq: Long,
    val isFullSnapshot: Boolean = false,
    val tasks: List<TaskDto> = emptyList(),
    val tags: List<TagDto> = emptyList(),
    val settings: UserSettingsDto? = null,
    val changes: List<SyncChangeDto> = emptyList()
)
