package com.azumi.floatodo.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.azumi.floatodo.AzumiFloatApp
import com.azumi.floatodo.data.TagEntity
import com.azumi.floatodo.data.TaskEntity
import com.azumi.floatodo.data.TaskLogic
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.time.Instant
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId

@Composable
fun TodoScreen(
    app: AzumiFloatApp,
    isOverlayMode: Boolean = false,
    onCollapseOverlay: () -> Unit = {},
    overlayActive: Boolean = false,
    hasOverlayPermission: Boolean = true,
    onRequestOverlayPermission: () -> Unit = {},
    onToggleOverlayService: (Boolean) -> Unit = {}
) {
    val scope = rememberCoroutineScope()
    val incomplete by app.repository.observeIncomplete().collectAsState(initial = emptyList())
    val completed by app.repository.observeCompleted().collectAsState(initial = emptyList())
    val tags by app.repository.observeTags().collectAsState(initial = emptyList())
    val taskTags by app.repository.observeTaskTags().collectAsState(initial = emptyList())
    val syncStatus by app.syncEngine.status.collectAsState()
    val isOnline by app.syncEngine.isOnline.collectAsState()

    var selectedTagId by remember { mutableStateOf<String?>(null) }
    var quickAddText by remember { mutableStateOf("") }
    var quickAddPriority by remember { mutableIntStateOf(2) }
    var showCompleted by remember { mutableStateOf(false) }
    var showSettings by remember { mutableStateOf(false) }
    var showQuickTagBar by remember { mutableStateOf(false) }
    var quickTagName by remember { mutableStateOf("") }
    val tagPalette = remember { listOf("#D47A79", "#C6A66C", "#6DA982", "#6A94B8", "#9B86B8", "#727D8B") }
    var quickTagColor by remember { mutableStateOf(tagPalette.first()) }
    var editingTask by remember { mutableStateOf<TaskEntity?>(null) }
    var undoTaskId by remember { mutableStateOf<String?>(null) }
    var undoTitle by remember { mutableStateOf("") }

    LaunchedEffect(undoTaskId) {
        if (undoTaskId != null) {
            delay(5000)
            undoTaskId = null
        }
    }

    val tagById = remember(tags) { tags.associateBy { it.id } }
    val tagIdsByTask = remember(taskTags) { taskTags.groupBy({ it.taskId }, { it.tagId }) }
    val filteredTasks = remember(incomplete, selectedTagId, tagIdsByTask) {
        if (selectedTagId == null) incomplete
        else incomplete.filter { (tagIdsByTask[it.id] ?: emptyList()).contains(selectedTagId) }
    }
    val nowMs = System.currentTimeMillis()

    Column(
        modifier = Modifier
            .fillMaxSize()
            .background(AzumiColors.BgPrimary)
            .padding(horizontal = 12.dp, vertical = 10.dp)
    ) {
        // Header
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Text(
                text = "待办 ${incomplete.size}",
                color = AzumiColors.TextPrimary,
                fontSize = 18.sp,
                fontWeight = FontWeight.SemiBold
            )
            Spacer(modifier = Modifier.width(8.dp))
            Box(
                modifier = Modifier
                    .size(7.dp)
                    .clip(CircleShape)
                    .background(if (isOnline) AzumiColors.SyncOnline else AzumiColors.PriorityLow)
            )
            Spacer(modifier = Modifier.weight(1f))
            if (!isOverlayMode) {
                TextButton(onClick = { onToggleOverlayService(!overlayActive) }) {
                    Text(
                        text = if (overlayActive) "关闭浮窗" else "开启浮窗",
                        color = if (overlayActive) AzumiColors.PriorityMedium else AzumiColors.TextSecondary,
                        fontSize = 12.sp
                    )
                }
            }
            TextButton(onClick = {
                editingTask = null
                showSettings = !showSettings
            }) {
                Text("设置", color = AzumiColors.TextSecondary, fontSize = 12.sp)
            }
        }

        // Overlay permission hint (only in main app)
        if (!isOverlayMode && !hasOverlayPermission) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(bottom = 8.dp)
                    .clip(RoundedCornerShape(8.dp))
                    .background(AzumiColors.BgSecondary)
                    .border(1.dp, AzumiColors.PriorityMedium.copy(alpha = 0.5f), RoundedCornerShape(8.dp))
                    .clickable { onRequestOverlayPermission() }
                    .padding(horizontal = 12.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "点此授予「悬浮窗权限」，启用桌面边缘常驻入口",
                    color = AzumiColors.PriorityMedium,
                    fontSize = 12.sp
                )
            }
        }

        if (showSettings) {
            SettingsInlinePanel(
                app = app,
                syncStatus = syncStatus,
                onBack = { showSettings = false }
            )
            return@Column
        }

        editingTask?.let { task ->
            TaskEditorInlinePanel(
                task = task,
                allTags = tags,
                assignedTagIds = tagIdsByTask[task.id] ?: emptyList(),
                onBack = { editingTask = null },
                onSave = { title, prio, deadlineMs, newTagIds, notes ->
                    scope.launch {
                        app.repository.updateTask(task.id, title, prio, deadlineMs, newTagIds, notes)
                        editingTask = null
                    }
                },
                onCreateTag = { name, color ->
                    app.repository.createTag(name, color)
                },
                onDelete = {
                    scope.launch {
                        app.repository.deleteTask(task.id)
                        editingTask = null
                    }
                }
            )
            return@Column
        }

        // Tag Filter Bar + Inline Quick Tag Creator
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(bottom = if (showQuickTagBar) 6.dp else 8.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            TagChip(
                name = "全部",
                colorHex = "#9298A3",
                selected = selectedTagId == null,
                onClick = { selectedTagId = null }
            )
            tags.forEach { tag ->
                TagChip(
                    name = tag.name,
                    colorHex = tag.color,
                    selected = selectedTagId == tag.id,
                    onClick = { selectedTagId = if (selectedTagId == tag.id) null else tag.id }
                )
            }
            Text(
                text = "＋ 标签",
                color = AzumiColors.TextSecondary,
                fontSize = 11.5.sp,
                modifier = Modifier
                    .clip(RoundedCornerShape(6.dp))
                    .background(AzumiColors.BgSecondary)
                    .border(1.dp, AzumiColors.Border, RoundedCornerShape(6.dp))
                    .clickable { showQuickTagBar = !showQuickTagBar }
                    .padding(horizontal = 9.dp, vertical = 5.dp)
            )
        }

        if (showQuickTagBar) {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(bottom = 8.dp)
                    .clip(RoundedCornerShape(8.dp))
                    .background(AzumiColors.BgSecondary)
                    .border(1.dp, AzumiColors.Border, RoundedCornerShape(8.dp))
                    .padding(8.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                Row(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Box(modifier = Modifier.weight(1f)) {
                        DarkInputBox(
                            value = quickTagName,
                            onValueChange = { quickTagName = it },
                            placeholder = "输入标签名",
                            onDone = {
                                val clean = quickTagName.trim()
                                if (clean.isNotEmpty()) {
                                    scope.launch { app.repository.createTag(clean, quickTagColor) }
                                    quickTagName = ""
                                    showQuickTagBar = false
                                }
                            }
                        )
                    }
                    PresetChip("创建") {
                        val clean = quickTagName.trim()
                        if (clean.isNotEmpty()) {
                            scope.launch { app.repository.createTag(clean, quickTagColor) }
                            quickTagName = ""
                            showQuickTagBar = false
                        }
                    }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    tagPalette.forEach { hex ->
                        val selected = hex == quickTagColor
                        Box(
                            modifier = Modifier
                                .size(22.dp)
                                .clip(CircleShape)
                                .border(
                                    width = if (selected) 1.5.dp else 0.dp,
                                    color = if (selected) AzumiColors.TextPrimary else AzumiColors.BgSecondary,
                                    shape = CircleShape
                                )
                                .clickable { quickTagColor = hex },
                            contentAlignment = Alignment.Center
                        ) {
                            Box(
                                modifier = Modifier
                                    .size(13.dp)
                                    .clip(CircleShape)
                                    .background(AzumiColors.parseHex(hex))
                            )
                        }
                    }
                }
            }
        }

        // Task List
        LazyColumn(
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth(),
            verticalArrangement = Arrangement.spacedBy(6.dp)
        ) {
            if (filteredTasks.isEmpty()) {
                item {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(vertical = 32.dp),
                        contentAlignment = Alignment.Center
                    ) {
                        Text("暂无待办，在下方输入添加", color = AzumiColors.TextSecondary, fontSize = 13.sp)
                    }
                }
            } else {
                items(filteredTasks, key = { it.id }) { task ->
                    val taskTagEntities = (tagIdsByTask[task.id] ?: emptyList()).mapNotNull { tagById[it] }
                    TaskRowItem(
                        task = task,
                        tags = taskTagEntities,
                        nowMs = nowMs,
                        onToggleComplete = {
                            scope.launch {
                                app.repository.toggleComplete(task.id)
                                undoTaskId = task.id
                                undoTitle = task.title
                            }
                        },
                        onCyclePriority = { scope.launch { app.repository.cyclePriority(task.id) } },
                        onClick = { editingTask = task }
                    )
                }
            }

            // Collapsible Completed History
            item {
                Text(
                    text = if (showCompleted) "▾ 已完成 (${completed.size})" else "▸ 已完成 (${completed.size})",
                    color = AzumiColors.TextSecondary,
                    fontSize = 12.sp,
                    modifier = Modifier
                        .clickable { showCompleted = !showCompleted }
                        .padding(vertical = 8.dp, horizontal = 4.dp)
                )
            }
            if (showCompleted) {
                items(completed, key = { "done-${it.id}" }) { task ->
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(7.dp))
                            .background(AzumiColors.BgSecondary.copy(alpha = 0.6f))
                            .border(1.dp, AzumiColors.Border.copy(alpha = 0.6f), RoundedCornerShape(7.dp))
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Text(
                            text = task.title,
                            color = AzumiColors.TextSecondary,
                            fontSize = 13.sp,
                            textDecoration = TextDecoration.LineThrough,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f)
                        )
                        Text(
                            text = "恢复",
                            color = AzumiColors.PriorityMedium,
                            fontSize = 12.sp,
                            modifier = Modifier
                                .clickable { scope.launch { app.repository.restoreTask(task.id) } }
                                .padding(horizontal = 8.dp)
                        )
                        Text(
                            text = "删除",
                            color = AzumiColors.PriorityHigh,
                            fontSize = 12.sp,
                            modifier = Modifier.clickable { scope.launch { app.repository.deleteTask(task.id) } }
                        )
                    }
                }
            }
        }

        // 5s Undo Bar
        if (undoTaskId != null) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(top = 6.dp)
                    .clip(RoundedCornerShape(7.dp))
                    .background(AzumiColors.BgHover)
                    .border(1.dp, AzumiColors.Border, RoundedCornerShape(7.dp))
                    .padding(horizontal = 12.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Text(
                    text = "已完成「${undoTitle.take(12)}」",
                    color = AzumiColors.TextPrimary,
                    fontSize = 12.5.sp,
                    modifier = Modifier.weight(1f)
                )
                Text(
                    text = "撤销",
                    color = AzumiColors.PriorityMedium,
                    fontSize = 12.5.sp,
                    fontWeight = FontWeight.Medium,
                    modifier = Modifier.clickable {
                        val id = undoTaskId ?: return@clickable
                        undoTaskId = null
                        scope.launch { app.repository.restoreTask(id) }
                    }
                )
            }
        }

        // Bottom Quick Add Bar
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(top = 8.dp)
                .clip(RoundedCornerShape(8.dp))
                .background(AzumiColors.BgSecondary)
                .border(1.dp, AzumiColors.Border, RoundedCornerShape(8.dp))
                .padding(horizontal = 10.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Box(
                modifier = Modifier
                    .size(18.dp)
                    .clickable { quickAddPriority = TaskLogic.nextPriority(quickAddPriority) },
                contentAlignment = Alignment.Center
            ) {
                Box(
                    modifier = Modifier
                        .size(10.dp)
                        .clip(CircleShape)
                        .background(AzumiColors.forPriority(quickAddPriority))
                )
            }
            Spacer(modifier = Modifier.width(8.dp))
            Box(modifier = Modifier.weight(1f)) {
                if (quickAddText.isEmpty()) {
                    Text("＋ 添加待办...", color = AzumiColors.TextSecondary, fontSize = 14.sp)
                }
                BasicTextField(
                    value = quickAddText,
                    onValueChange = { quickAddText = it },
                    textStyle = TextStyle(color = AzumiColors.TextPrimary, fontSize = 14.sp),
                    singleLine = true,
                    cursorBrush = SolidColor(AzumiColors.TextPrimary),
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Done),
                    keyboardActions = KeyboardActions(onDone = {
                        val clean = quickAddText.trim()
                        if (clean.isNotEmpty()) {
                            scope.launch {
                                app.repository.createTask(
                                    title = clean,
                                    priority = quickAddPriority,
                                    tagIds = selectedTagId?.let { listOf(it) } ?: emptyList()
                                )
                            }
                            quickAddText = ""
                        }
                    }),
                    modifier = Modifier.fillMaxWidth()
                )
            }
            Spacer(modifier = Modifier.width(8.dp))
            Text(
                text = "添加",
                color = AzumiColors.TextPrimary,
                fontSize = 13.sp,
                modifier = Modifier
                    .clip(RoundedCornerShape(6.dp))
                    .background(AzumiColors.BgHover)
                    .clickable {
                        val clean = quickAddText.trim()
                        if (clean.isNotEmpty()) {
                            scope.launch {
                                app.repository.createTask(
                                    title = clean,
                                    priority = quickAddPriority,
                                    tagIds = selectedTagId?.let { listOf(it) } ?: emptyList()
                                )
                            }
                            quickAddText = ""
                        }
                    }
                    .padding(horizontal = 10.dp, vertical = 5.dp)
            )
        }
    }
}

@Composable
private fun TagChip(name: String, colorHex: String, selected: Boolean, onClick: () -> Unit) {
    Row(
        modifier = Modifier
            .clip(RoundedCornerShape(6.dp))
            .background(if (selected) AzumiColors.BgHover else AzumiColors.BgSecondary)
            .border(1.dp, if (selected) AzumiColors.TextSecondary.copy(alpha = 0.5f) else AzumiColors.Border, RoundedCornerShape(6.dp))
            .clickable { onClick() }
            .padding(horizontal = 9.dp, vertical = 5.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Box(
            modifier = Modifier
                .size(6.dp)
                .clip(CircleShape)
                .background(AzumiColors.parseHex(colorHex))
        )
        Spacer(modifier = Modifier.width(5.dp))
        Text(
            text = name,
            color = if (selected) AzumiColors.TextPrimary else AzumiColors.TextSecondary,
            fontSize = 11.5.sp
        )
    }
}

@Composable
private fun TaskRowItem(
    task: TaskEntity,
    tags: List<TagEntity>,
    nowMs: Long,
    onToggleComplete: () -> Unit,
    onCyclePriority: () -> Unit,
    onClick: () -> Unit
) {
    val prioColor = AzumiColors.forPriority(task.priority)
    val dlColor = when {
        TaskLogic.isOverdue(task.deadlineEpochMs, nowMs) -> AzumiColors.PriorityHigh
        TaskLogic.isDueSoon(task.deadlineEpochMs, nowMs) -> AzumiColors.PriorityMedium
        else -> AzumiColors.TextSecondary
    }

    Row(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(8.dp))
            .background(AzumiColors.BgSecondary)
            .border(1.dp, AzumiColors.Border, RoundedCornerShape(8.dp))
            .clickable { onClick() },
        verticalAlignment = Alignment.CenterVertically
    ) {
        Box(
            modifier = Modifier
                .width(5.dp)
                .height(58.dp)
                .background(prioColor)
                .clickable { onCyclePriority() }
        )
        Box(
            modifier = Modifier
                .size(44.dp)
                .clickable { onToggleComplete() },
            contentAlignment = Alignment.Center
        ) {
            Box(
                modifier = Modifier
                    .size(18.dp)
                    .clip(RoundedCornerShape(5.dp))
                    .border(1.5.dp, prioColor, RoundedCornerShape(5.dp))
            )
        }
        Column(
            modifier = Modifier
                .weight(1f)
                .padding(vertical = 8.dp, horizontal = 4.dp)
        ) {
            Text(
                text = task.title,
                color = AzumiColors.TextPrimary,
                fontSize = 14.5.sp,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis
            )
            if (task.deadlineEpochMs != null || tags.isNotEmpty()) {
                Spacer(modifier = Modifier.height(4.dp))
                Row(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    if (task.deadlineEpochMs != null) {
                        Text(
                            text = TaskLogic.formatDeadline(task.deadlineEpochMs, nowMs),
                            color = dlColor,
                            fontSize = 11.5.sp
                        )
                    }
                    tags.take(3).forEach { tag ->
                        Text(
                            text = tag.name,
                            color = AzumiColors.TextSecondary,
                            fontSize = 10.5.sp,
                            modifier = Modifier
                                .clip(RoundedCornerShape(4.dp))
                                .background(AzumiColors.BgPrimary)
                                .padding(horizontal = 5.dp, vertical = 1.dp)
                        )
                    }
                }
            }
        }
        Spacer(modifier = Modifier.width(8.dp))
    }
}

@Composable
private fun TaskEditorInlinePanel(
    task: TaskEntity,
    allTags: List<TagEntity>,
    assignedTagIds: List<String>,
    onBack: () -> Unit,
    onSave: (String, Int, Long?, List<String>, String?) -> Unit,
    onCreateTag: suspend (String, String) -> TagEntity,
    onDelete: () -> Unit
) {
    val scope = rememberCoroutineScope()
    var title by remember(task.id) { mutableStateOf(task.title) }
    var notes by remember(task.id) { mutableStateOf(task.notes ?: "") }
    var priority by remember(task.id) { mutableIntStateOf(task.priority) }
    var deadlineMs by remember(task.id) { mutableStateOf(task.deadlineEpochMs) }
    var selectedTags by remember(task.id) { mutableStateOf(assignedTagIds.toSet()) }
    var newTagName by remember { mutableStateOf("") }

    Column(
        modifier = Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(vertical = 4.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
        Row(modifier = Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Text("编辑任务", color = AzumiColors.TextPrimary, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
            Spacer(modifier = Modifier.weight(1f))
            Text("← 返回", color = AzumiColors.TextSecondary, modifier = Modifier.clickable { onBack() })
        }

        DarkInputBox(title, { title = it }, "任务标题")
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            listOf(3 to "高", 2 to "中", 1 to "低").forEach { (p, label) ->
                val color = AzumiColors.forPriority(p)
                Text(
                    text = label,
                    color = if (priority == p) color else AzumiColors.TextSecondary,
                    modifier = Modifier
                        .clip(RoundedCornerShape(6.dp))
                        .background(AzumiColors.BgSecondary)
                        .border(1.dp, if (priority == p) color else AzumiColors.Border, RoundedCornerShape(6.dp))
                        .clickable { priority = p }
                        .padding(horizontal = 18.dp, vertical = 7.dp)
                )
            }
        }

        Text(
            text = "截止：${TaskLogic.formatDeadline(deadlineMs, System.currentTimeMillis())}",
            color = AzumiColors.TextSecondary,
            fontSize = 12.sp
        )
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            PresetChip("今天18:00") {
                deadlineMs = LocalDate.now().atTime(LocalTime.of(18, 0)).atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()
            }
            PresetChip("明天10:00") {
                deadlineMs = LocalDate.now().plusDays(1).atTime(LocalTime.of(10, 0)).atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()
            }
            PresetChip("1小时后") {
                deadlineMs = Instant.now().toEpochMilli() + 3600_000L
            }
            PresetChip("清除") { deadlineMs = null }
        }

        Row(
            modifier = Modifier.horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(6.dp)
        ) {
            allTags.forEach { tag ->
                TagChip(
                    name = tag.name,
                    colorHex = tag.color,
                    selected = selectedTags.contains(tag.id),
                    onClick = {
                        selectedTags = if (selectedTags.contains(tag.id)) selectedTags - tag.id else selectedTags + tag.id
                    }
                )
            }
        }

        Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(modifier = Modifier.weight(1f)) {
                DarkInputBox(
                    value = newTagName,
                    onValueChange = { newTagName = it },
                    placeholder = "新建标签名",
                    onDone = {
                        val clean = newTagName.trim()
                        if (clean.isNotEmpty()) {
                            val palette = listOf("#D47A79", "#C6A66C", "#6DA982", "#6A94B8", "#9B86B8", "#727D8B")
                            val color = palette[allTags.size % palette.size]
                            newTagName = ""
                            scope.launch {
                                val created = onCreateTag(clean, color)
                                selectedTags = selectedTags + created.id
                            }
                        }
                    }
                )
            }
            PresetChip("＋标签") {
                val clean = newTagName.trim()
                if (clean.isNotEmpty()) {
                    val palette = listOf("#D47A79", "#C6A66C", "#6DA982", "#6A94B8", "#9B86B8", "#727D8B")
                    val color = palette[allTags.size % palette.size]
                    newTagName = ""
                    scope.launch {
                        val created = onCreateTag(clean, color)
                        selectedTags = selectedTags + created.id
                    }
                }
            }
        }

        DarkInputBox(notes, { notes = it }, "备注（可选）")

        Row(modifier = Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Button(
                onClick = { onDelete() },
                colors = ButtonDefaults.buttonColors(containerColor = AzumiColors.BgSecondary)
            ) { Text("删除", color = AzumiColors.PriorityHigh) }
            Button(
                onClick = {
                    if (title.isNotBlank()) onSave(title, priority, deadlineMs, selectedTags.toList(), notes)
                },
                colors = ButtonDefaults.buttonColors(containerColor = AzumiColors.BgHover)
            ) { Text("保存", color = AzumiColors.TextPrimary) }
        }
    }
}

@Composable
private fun PresetChip(text: String, onClick: () -> Unit) {
    Text(
        text = text,
        color = AzumiColors.TextSecondary,
        fontSize = 11.5.sp,
        modifier = Modifier
            .clip(RoundedCornerShape(6.dp))
            .background(AzumiColors.BgSecondary)
            .border(1.dp, AzumiColors.Border, RoundedCornerShape(6.dp))
            .clickable { onClick() }
            .padding(horizontal = 8.dp, vertical = 5.dp)
    )
}

@Composable
private fun DarkInputBox(
    value: String,
    onValueChange: (String) -> Unit,
    placeholder: String,
    isPassword: Boolean = false,
    onDone: (() -> Unit)? = null
) {
    Box(
        modifier = Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(6.dp))
            .background(AzumiColors.BgSecondary)
            .border(1.dp, AzumiColors.Border, RoundedCornerShape(6.dp))
            .padding(horizontal = 10.dp, vertical = 10.dp)
    ) {
        if (value.isEmpty()) Text(placeholder, color = AzumiColors.TextSecondary, fontSize = 13.sp)
        BasicTextField(
            value = value,
            onValueChange = onValueChange,
            textStyle = TextStyle(color = AzumiColors.TextPrimary, fontSize = 13.sp),
            singleLine = true,
            cursorBrush = SolidColor(AzumiColors.TextPrimary),
            visualTransformation = if (isPassword) PasswordVisualTransformation() else androidx.compose.ui.text.input.VisualTransformation.None,
            keyboardOptions = KeyboardOptions(imeAction = if (onDone != null) ImeAction.Done else ImeAction.Default),
            keyboardActions = KeyboardActions(onDone = { onDone?.invoke() }),
            modifier = Modifier.fillMaxWidth()
        )
    }
}

@Composable
private fun SettingsInlinePanel(
    app: AzumiFloatApp,
    syncStatus: String,
    onBack: () -> Unit
) {
    val scope = rememberCoroutineScope()
    var serverUrl by remember { mutableStateOf(app.prefs.serverUrl) }
    var username by remember { mutableStateOf(app.prefs.username ?: "") }
    var password by remember { mutableStateOf("") }
    var repeatReminders by remember { mutableStateOf(app.prefs.repeatOverdueReminders) }
    var msg by remember { mutableStateOf(syncStatus) }

    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Row(modifier = Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Text("设置与同步", color = AzumiColors.TextPrimary, fontSize = 15.sp, fontWeight = FontWeight.SemiBold)
            Spacer(modifier = Modifier.weight(1f))
            Text("← 返回", color = AzumiColors.TextSecondary, modifier = Modifier.clickable { onBack() })
        }

        Row(modifier = Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            Text("开启逾期重复提醒", color = AzumiColors.TextPrimary, fontSize = 13.sp, modifier = Modifier.weight(1f))
            Switch(
                checked = repeatReminders,
                onCheckedChange = {
                    repeatReminders = it
                    app.prefs.repeatOverdueReminders = it
                }
            )
        }

        Text("服务器地址", color = AzumiColors.TextSecondary, fontSize = 11.5.sp)
        DarkInputBox(serverUrl, { serverUrl = it }, "http://your-server:5080")
        Text("用户名", color = AzumiColors.TextSecondary, fontSize = 11.5.sp)
        DarkInputBox(username, { username = it }, "用户名")
        Text("密码", color = AzumiColors.TextSecondary, fontSize = 11.5.sp)
        DarkInputBox(password, { password = it }, "密码", isPassword = true)

        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            PresetChip("登录") {
                scope.launch(kotlinx.coroutines.Dispatchers.IO) {
                    val (_, res) = app.syncEngine.login(serverUrl, username, password)
                    msg = res
                }
            }
            PresetChip("注册") {
                scope.launch(kotlinx.coroutines.Dispatchers.IO) {
                    val (_, res) = app.syncEngine.register(serverUrl, username, password)
                    msg = res
                }
            }
            PresetChip("立即同步") {
                scope.launch { app.syncEngine.syncNow() }
            }
            PresetChip("退出") {
                app.syncEngine.logout()
                msg = "已退出登录"
            }
        }
        Text(msg, color = AzumiColors.TextSecondary, fontSize = 12.sp)
    }
}
