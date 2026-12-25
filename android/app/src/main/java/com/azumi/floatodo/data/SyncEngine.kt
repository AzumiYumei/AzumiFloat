package com.azumi.floatodo.data

import android.content.Context
import android.os.Build
import com.azumi.floatodo.widget.TodoWidgetProvider
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import java.net.URLEncoder
import java.util.concurrent.TimeUnit

class SyncEngine(
    private val context: Context,
    private val db: AppDatabase,
    private val repo: TaskRepository,
    private val prefs: PrefsStore
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val json = Json { ignoreUnknownKeys = true; encodeDefaults = true }
    private val jsonMedia = "application/json; charset=utf-8".toMediaType()
    private val syncMutex = Mutex()

    private val client = OkHttpClient.Builder()
        .connectTimeout(15, TimeUnit.SECONDS)
        .readTimeout(20, TimeUnit.SECONDS)
        .pingInterval(30, TimeUnit.SECONDS)
        .build()

    private var webSocket: WebSocket? = null
    private var shouldRunWs = false

    private val _status = MutableStateFlow(if (prefs.isLoggedIn) "等待同步..." else "本地模式（未登录）")
    val status: StateFlow<String> = _status

    private val _isOnline = MutableStateFlow(false)
    val isOnline: StateFlow<Boolean> = _isOnline

    init {
        repo.onLocalMutation = {
            if (prefs.isLoggedIn) {
                scope.launch { syncNow() }
            }
        }
    }

    fun start() {
        if (!prefs.isLoggedIn) return
        shouldRunWs = true
        connectWebSocket()
        scope.launch { syncNow() }
    }

    fun stop() {
        shouldRunWs = false
        webSocket?.close(1000, "stop")
        webSocket = null
        _isOnline.value = false
    }

    suspend fun login(serverUrl: String, username: String, password: String): Pair<Boolean, String> =
        authenticate(serverUrl, "/api/v1/auth/login", username, password)

    suspend fun register(serverUrl: String, username: String, password: String): Pair<Boolean, String> =
        authenticate(serverUrl, "/api/v1/auth/register", username, password)

    private fun authenticate(serverUrl: String, path: String, username: String, password: String): Pair<Boolean, String> {
        return try {
            val base = serverUrl.trim().trimEnd('/')
            prefs.serverUrl = base
            val bodyJson = json.encodeToString(
                AuthRequest(
                    username = username.trim(),
                    password = password,
                    deviceId = prefs.deviceId,
                    deviceName = Build.MODEL ?: "Android",
                    platform = "android"
                )
            )
            val req = Request.Builder()
                .url(base + path)
                .post(bodyJson.toRequestBody(jsonMedia))
                .build()

            client.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) {
                    return false to "失败 (${resp.code})"
                }
                val text = resp.body?.string() ?: return false to "空响应"
                val auth = json.decodeFromString<AuthResponse>(text)
                prefs.accessToken = auth.accessToken
                prefs.refreshToken = auth.refreshToken
                prefs.username = auth.user.username
                prefs.cursorSeq = 0L
                start()
                true to "已登录：${auth.user.username}"
            }
        } catch (e: Exception) {
            false to "连接失败: ${e.message}"
        }
    }

    fun logout() {
        stop()
        prefs.clearAuth()
        _status.value = "本地模式（未登录）"
    }

    suspend fun syncNow() {
        if (!prefs.isLoggedIn) return
        if (!syncMutex.tryLock()) return

        try {
            _status.value = "正在同步..."
            val base = prefs.serverUrl

            // Push pending outbox ops
            val pending = db.syncOutboxDao().getAll()
            if (pending.isNotEmpty()) {
                val mutations = pending.map { op ->
                    val fields = op.changedFieldsJson?.let { runCatching { json.decodeFromString<List<String>>(it) }.getOrNull() }
                    val task = if (op.entityType == "task" && op.payloadJson != null) {
                        runCatching { json.decodeFromString<TaskDto>(op.payloadJson) }.getOrNull()
                    } else null
                    val tag = if (op.entityType == "tag" && op.payloadJson != null) {
                        runCatching { json.decodeFromString<TagDto>(op.payloadJson) }.getOrNull()
                    } else null
                    SyncMutationDto(
                        entityType = op.entityType,
                        entityId = op.entityId,
                        op = op.op,
                        clientUpdatedAtUtc = TaskLogic.isoFromEpochMs(op.clientUpdatedAtEpochMs)!!,
                        changedFields = fields,
                        task = task,
                        tag = tag
                    )
                }

                val pushJson = json.encodeToString(SyncPushRequest(prefs.deviceId, mutations))
                val resp = executeAuthorized {
                    Request.Builder()
                        .url("$base/api/v1/sync")
                        .post(pushJson.toRequestBody(jsonMedia))
                        .build()
                }
                resp.use {
                    if (it.isSuccessful) {
                        db.syncOutboxDao().deleteUpTo(pending.maxOf { op -> op.id })
                    } else {
                        _isOnline.value = false
                        _status.value = "上传失败 (${it.code})"
                        return
                    }
                }
            }

            // Pull delta or snapshot
            val pullResp = executeAuthorized {
                Request.Builder()
                    .url("$base/api/v1/sync?sinceSeq=${prefs.cursorSeq}")
                    .get()
                    .build()
            }
            pullResp.use { resp ->
                if (!resp.isSuccessful) {
                    _isOnline.value = false
                    _status.value = "拉取失败 (${resp.code})"
                    return
                }
                val body = resp.body?.string() ?: return
                val pulled = json.decodeFromString<SyncPullResponse>(body)
                var changed = false
                if (pulled.isFullSnapshot) {
                    pulled.tags.forEach { repo.applyRemoteTag(it) }
                    pulled.tasks.forEach { repo.applyRemoteTask(it) }
                    changed = true
                } else {
                    pulled.changes.forEach { c ->
                        if (c.entityType == "task" && c.task != null) {
                            repo.applyRemoteTask(c.task)
                            changed = true
                        } else if (c.entityType == "tag" && c.tag != null) {
                            repo.applyRemoteTag(c.tag)
                            changed = true
                        }
                    }
                }
                if (pulled.cursorSeq > prefs.cursorSeq) {
                    prefs.cursorSeq = pulled.cursorSeq
                }
                if (changed) {
                    TodoWidgetProvider.requestUpdate(context)
                }
            }

            val left = db.syncOutboxDao().count()
            _isOnline.value = left == 0
            _status.value = if (left == 0) "已同步" else "待同步 $left 项"
        } catch (e: Exception) {
            _isOnline.value = false
            _status.value = "离线"
        } finally {
            syncMutex.unlock()
        }
    }

    private fun executeAuthorized(builder: () -> Request): Response {
        val req1 = builder().newBuilder()
            .header("Authorization", "Bearer ${prefs.accessToken ?: ""}")
            .build()
        val resp1 = client.newCall(req1).execute()
        if (resp1.code == 401 && refreshTokens()) {
            resp1.close()
            val req2 = builder().newBuilder()
                .header("Authorization", "Bearer ${prefs.accessToken ?: ""}")
                .build()
            return client.newCall(req2).execute()
        }
        return resp1
    }

    private fun refreshTokens(): Boolean {
        val refresh = prefs.refreshToken ?: return false
        return try {
            val body = json.encodeToString(RefreshRequest(refresh, prefs.deviceId))
            val req = Request.Builder()
                .url("${prefs.serverUrl}/api/v1/auth/refresh")
                .post(body.toRequestBody(jsonMedia))
                .build()
            client.newCall(req).execute().use { resp ->
                if (!resp.isSuccessful) return false
                val text = resp.body?.string() ?: return false
                val auth = json.decodeFromString<AuthResponse>(text)
                prefs.accessToken = auth.accessToken
                prefs.refreshToken = auth.refreshToken
                true
            }
        } catch (_: Exception) {
            false
        }
    }

    private fun connectWebSocket() {
        webSocket?.close(1000, "reconnect")
        val base = prefs.serverUrl
        val wsBase = when {
            base.startsWith("https://", true) -> "wss://" + base.removePrefix("https://")
            base.startsWith("http://", true) -> "ws://" + base.removePrefix("http://")
            else -> "ws://$base"
        }
        val token = URLEncoder.encode(prefs.accessToken ?: "", "UTF-8")
        val dev = URLEncoder.encode(prefs.deviceId, "UTF-8")
        val req = Request.Builder().url("$wsBase/api/v1/ws?access_token=$token&deviceId=$dev").build()

        webSocket = client.newWebSocket(req, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) {
                _isOnline.value = true
                scope.launch { syncNow() }
            }

            override fun onMessage(webSocket: WebSocket, text: String) {
                if (text.contains("sync_available", ignoreCase = true)) {
                    scope.launch { syncNow() }
                }
            }

            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                _isOnline.value = false
                if (shouldRunWs && prefs.isLoggedIn) {
                    scope.launch {
                        delay(5_000)
                        if (shouldRunWs) connectWebSocket()
                    }
                }
            }
        })
    }
}
