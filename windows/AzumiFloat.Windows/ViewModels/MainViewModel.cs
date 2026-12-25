using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Threading;
using AzumiFloat.Shared.Logic;
using AzumiFloat.Shared.Models;
using AzumiFloat.Windows.Data;
using AzumiFloat.Windows.Sync;

namespace AzumiFloat.Windows.ViewModels;

public abstract class NotifyBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public sealed class TagChipVm : NotifyBase
{
    public Guid? Id { get; init; } // null means "全部"
    public string Name { get; init; } = string.Empty;
    public string ColorHex { get; init; } = "#727D8B";
    public SolidColorBrush DotBrush => BrushHelper.Get(ColorHex);

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetField(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(BackgroundBrush));
                OnPropertyChanged(nameof(BorderBrush));
                OnPropertyChanged(nameof(ForegroundBrush));
            }
        }
    }

    public SolidColorBrush BackgroundBrush => BrushHelper.Get(IsSelected ? "#2E333C" : "#1D2025");
    public SolidColorBrush BorderBrush => BrushHelper.Get(IsSelected ? "#4E5664" : "#2D3138");
    public SolidColorBrush ForegroundBrush => BrushHelper.Get(IsSelected ? ColorTokens.TextPrimary : ColorTokens.TextSecondary);
}

public sealed class TaskItemVm : NotifyBase
{
    public TaskDto Model { get; }
    public Guid Id => Model.Id;
    public string Title => Model.Title;
    public int Priority => Model.Priority;
    public bool IsCompleted => Model.IsCompleted;
    public SolidColorBrush PriorityBrush => BrushHelper.Get(Model.PriorityEnum.ToColorHex());
    public string PriorityLabel => Model.PriorityEnum.ToDisplayName();

    public string DeadlineDisplay { get; }
    public SolidColorBrush DeadlineBrush { get; }
    public bool HasDeadline => Model.DeadlineUtc.HasValue;
    public List<TagChipVm> Tags { get; }

    private bool _isHighlighted;
    public bool IsHighlighted
    {
        get => _isHighlighted;
        set => SetField(ref _isHighlighted, value);
    }

    public TaskItemVm(TaskDto model, IReadOnlyDictionary<Guid, TagDto> tagLookup, bool isHighlighted)
    {
        Model = model;
        _isHighlighted = isHighlighted;

        var now = DateTimeOffset.UtcNow;
        DeadlineDisplay = model.DeadlineUtc.HasValue
            ? ReminderEvaluator.FormatDeadline(model.DeadlineUtc, now)
            : string.Empty;

        var urgency = ReminderEvaluator.GetUrgency(model, now);
        DeadlineBrush = urgency switch
        {
            DeadlineUrgency.Overdue => BrushHelper.Get(ColorTokens.PriorityHigh),
            DeadlineUrgency.DueSoon => BrushHelper.Get(ColorTokens.PriorityMedium),
            _ => BrushHelper.Get(ColorTokens.TextSecondary)
        };

        Tags = model.TagIds
            .Select(id => tagLookup.GetValueOrDefault(id))
            .Where(t => t is not null && !t.DeletedAtUtc.HasValue)
            .Select(t => new TagChipVm { Id = t!.Id, Name = t.Name, ColorHex = t.Color })
            .ToList();
    }
}

public sealed class MainViewModel : NotifyBase
{
    private readonly LocalDatabase _db;
    private readonly SyncClient _sync;
    private readonly DispatcherTimer _undoTimer;
    private readonly DispatcherTimer _refreshTimer;

    private Guid? _selectedTagFilterId;
    private Guid? _highlightedTaskId;
    private TaskDto? _lastCompletedTask;
    private bool _showCompleted;
    private string _quickAddText = string.Empty;
    private TaskPriority _quickAddPriority = TaskPriority.Medium;
    private bool _hasPendingReminder;
    private string _syncStatusText = "本地模式";
    private SolidColorBrush _syncDotBrush = BrushHelper.Get(ColorTokens.SyncOffline);
    private string _undoMessage = string.Empty;
    private bool _isUndoVisible;
    private int _incompleteCount;
    private int _completedCount;
    private LocalAppSettings _settings;

    public ObservableCollection<TaskItemVm> IncompleteTasks { get; } = new();
    public ObservableCollection<TaskItemVm> CompactTasks { get; } = new();
    public ObservableCollection<TaskItemVm> CompletedTasks { get; } = new();
    public ObservableCollection<TagChipVm> FilterTags { get; } = new();
    public ObservableCollection<TagDto> AllTags { get; } = new();

    public LocalAppSettings Settings
    {
        get => _settings;
        private set => SetField(ref _settings, value);
    }

    public int IncompleteCount
    {
        get => _incompleteCount;
        private set
        {
            if (SetField(ref _incompleteCount, value))
            {
                OnPropertyChanged(nameof(HeaderTitle));
                OnPropertyChanged(nameof(CompactTitle));
                OnPropertyChanged(nameof(DockedCountText));
                OnPropertyChanged(nameof(HasNoTasks));
            }
        }
    }

    public int CompletedCount
    {
        get => _completedCount;
        private set
        {
            if (SetField(ref _completedCount, value))
            {
                OnPropertyChanged(nameof(CompletedToggleText));
            }
        }
    }

    public string HeaderTitle => $"待办 {IncompleteCount}";
    public string CompactTitle => $"{IncompleteCount} 项待办";
    public string DockedCountText => IncompleteCount > 99 ? "99+" : IncompleteCount.ToString();
    public string CompletedToggleText => ShowCompleted ? $"▾ 已完成 ({CompletedCount})" : $"▸ 已完成 ({CompletedCount})";
    public bool HasNoTasks => IncompleteTasks.Count == 0;
    public bool HasNoCompactTasks => CompactTasks.Count == 0;
    public bool IsTopMost => _settings.TopMost;
    public SolidColorBrush TopMostBrush => BrushHelper.Get(_settings.TopMost ? ColorTokens.PriorityMedium : ColorTokens.TextSecondary);
    public string TopMostLabel => _settings.TopMost ? "已置顶" : "置顶";

    public bool ShowCompleted
    {
        get => _showCompleted;
        set
        {
            if (SetField(ref _showCompleted, value))
            {
                OnPropertyChanged(nameof(CompletedToggleText));
            }
        }
    }

    public string QuickAddText
    {
        get => _quickAddText;
        set => SetField(ref _quickAddText, value);
    }

    public TaskPriority QuickAddPriority
    {
        get => _quickAddPriority;
        set
        {
            if (SetField(ref _quickAddPriority, value))
            {
                OnPropertyChanged(nameof(QuickAddPriorityBrush));
                OnPropertyChanged(nameof(QuickAddPriorityTooltip));
            }
        }
    }

    public SolidColorBrush QuickAddPriorityBrush => BrushHelper.Get(QuickAddPriority.ToColorHex());
    public string QuickAddPriorityTooltip => $"当前新任务优先级：{QuickAddPriority.ToDisplayName()}（点击切换）";

    public bool HasPendingReminder
    {
        get => _hasPendingReminder;
        set => SetField(ref _hasPendingReminder, value);
    }

    public string SyncStatusText
    {
        get => _syncStatusText;
        private set => SetField(ref _syncStatusText, value);
    }

    public SolidColorBrush SyncDotBrush
    {
        get => _syncDotBrush;
        private set => SetField(ref _syncDotBrush, value);
    }

    public string UndoMessage
    {
        get => _undoMessage;
        private set => SetField(ref _undoMessage, value);
    }

    public bool IsUndoVisible
    {
        get => _isUndoVisible;
        private set => SetField(ref _isUndoVisible, value);
    }

    public Guid? SelectedTagFilterId => _selectedTagFilterId;

    public event Action? CountOrStateChanged;

    public MainViewModel(LocalDatabase db, SyncClient sync)
    {
        _db = db;
        _sync = sync;
        _settings = _db.LoadSettings();

        _undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _undoTimer.Tick += (_, _) =>
        {
            _undoTimer.Stop();
            IsUndoVisible = false;
            _lastCompletedTask = null;
        };

        // Refresh relative deadline labels every minute
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _refreshTimer.Tick += (_, _) => Reload();
        _refreshTimer.Start();

        _sync.StateChanged += () => App.Current?.Dispatcher.BeginInvoke(UpdateSyncStatus);
        _sync.DataMergedFromRemote += () => App.Current?.Dispatcher.BeginInvoke(() =>
        {
            _settings = _db.LoadSettings();
            OnPropertyChanged(nameof(Settings));
            Reload();
        });

        UpdateSyncStatus();
        Reload();
    }

    private void UpdateSyncStatus()
    {
        SyncStatusText = _sync.StatusText;
        SyncDotBrush = _sync.State switch
        {
            SyncConnectionState.Online => BrushHelper.Get(ColorTokens.SyncOnline),
            SyncConnectionState.Syncing or SyncConnectionState.Connecting => BrushHelper.Get(ColorTokens.SyncPending),
            _ => BrushHelper.Get(ColorTokens.SyncOffline)
        };
    }

    public void Reload()
    {
        var tags = _db.GetTags();
        var tagLookup = tags.ToDictionary(t => t.Id);

        AllTags.Clear();
        foreach (var t in tags) AllTags.Add(t);

        FilterTags.Clear();
        FilterTags.Add(new TagChipVm { Id = null, Name = "全部", ColorHex = ColorTokens.TextSecondary, IsSelected = !_selectedTagFilterId.HasValue });
        foreach (var t in tags)
        {
            FilterTags.Add(new TagChipVm { Id = t.Id, Name = t.Name, ColorHex = t.Color, IsSelected = _selectedTagFilterId == t.Id });
        }

        var allTasks = _db.GetTasks();
        var sortedIncomplete = TaskSorter.SortIncomplete(allTasks);
        var sortedCompleted = TaskSorter.SortCompleted(allTasks);

        IncompleteCount = sortedIncomplete.Count;
        CompletedCount = sortedCompleted.Count;

        var filtered = _selectedTagFilterId.HasValue
            ? sortedIncomplete.Where(t => t.TagIds.Contains(_selectedTagFilterId.Value)).ToList()
            : sortedIncomplete;

        IncompleteTasks.Clear();
        foreach (var task in filtered)
        {
            IncompleteTasks.Add(new TaskItemVm(task, tagLookup, _highlightedTaskId == task.Id));
        }

        var compactCount = Math.Clamp(_settings.CompactTaskCount, 1, 3);
        CompactTasks.Clear();
        foreach (var task in sortedIncomplete.Take(compactCount))
        {
            CompactTasks.Add(new TaskItemVm(task, tagLookup, _highlightedTaskId == task.Id));
        }

        CompletedTasks.Clear();
        foreach (var task in sortedCompleted.Take(50))
        {
            CompletedTasks.Add(new TaskItemVm(task, tagLookup, false));
        }

        OnPropertyChanged(nameof(HasNoTasks));
        OnPropertyChanged(nameof(HasNoCompactTasks));
        OnPropertyChanged(nameof(IsTopMost));
        OnPropertyChanged(nameof(TopMostBrush));
        OnPropertyChanged(nameof(TopMostLabel));
        CountOrStateChanged?.Invoke();
    }

    public void SetTagFilter(Guid? tagId)
    {
        _selectedTagFilterId = tagId;
        Reload();
    }

    public void CycleQuickAddPriority()
    {
        QuickAddPriority = QuickAddPriority.Next();
    }

    public TaskDto? QuickAddTask()
    {
        var title = QuickAddText?.Trim();
        if (string.IsNullOrEmpty(title)) return null;

        var now = DateTimeOffset.UtcNow;
        var task = new TaskDto
        {
            Id = Guid.NewGuid(),
            Title = title,
            Priority = (int)QuickAddPriority,
            ReminderConfig = ReminderConfig.ForPriority(QuickAddPriority),
            TagIds = _selectedTagFilterId.HasValue ? new List<Guid> { _selectedTagFilterId.Value } : new List<Guid>(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Version = 1
        };

        _db.UpsertTask(task);
        _db.EnqueueSyncOp(new SyncMutationDto
        {
            EntityType = SyncEntityTypes.Task,
            EntityId = task.Id,
            Op = "upsert",
            ClientUpdatedAtUtc = now,
            Task = task
        });

        QuickAddText = string.Empty;
        Reload();
        _sync.SchedulePush();
        return task;
    }

    public void ToggleComplete(Guid taskId)
    {
        var task = _db.GetTasks(includeDeleted: true).FirstOrDefault(t => t.Id == taskId);
        if (task is null) return;

        var now = DateTimeOffset.UtcNow;
        if (task.IsCompleted)
        {
            task.CompletedAtUtc = null;
        }
        else
        {
            task.CompletedAtUtc = now;
            _lastCompletedTask = task;
            UndoMessage = $"已完成「{(task.Title.Length > 14 ? task.Title[..14] + "…" : task.Title)}」";
            IsUndoVisible = true;
            _undoTimer.Stop();
            _undoTimer.Start();
        }

        task.UpdatedAtUtc = now;
        task.Version += 1;
        _db.UpsertTask(task);
        _db.EnqueueSyncOp(new SyncMutationDto
        {
            EntityType = SyncEntityTypes.Task,
            EntityId = task.Id,
            Op = "upsert",
            ClientUpdatedAtUtc = now,
            ChangedFields = new List<string> { "completedAtUtc" },
            Task = task
        });

        if (_highlightedTaskId == taskId) _highlightedTaskId = null;
        Reload();
        _sync.SchedulePush();
    }

    public void UndoLastComplete()
    {
        if (_lastCompletedTask is null) return;
        _undoTimer.Stop();
        IsUndoVisible = false;

        var task = _db.GetTasks(includeDeleted: true).FirstOrDefault(t => t.Id == _lastCompletedTask.Id);
        _lastCompletedTask = null;
        if (task is null) return;

        var now = DateTimeOffset.UtcNow;
        task.CompletedAtUtc = null;
        task.UpdatedAtUtc = now;
        task.Version += 1;

        _db.UpsertTask(task);
        _db.EnqueueSyncOp(new SyncMutationDto
        {
            EntityType = SyncEntityTypes.Task,
            EntityId = task.Id,
            Op = "upsert",
            ClientUpdatedAtUtc = now,
            ChangedFields = new List<string> { "completedAtUtc" },
            Task = task
        });

        Reload();
        _sync.SchedulePush();
    }

    public void CycleTaskPriority(Guid taskId)
    {
        var task = _db.GetTasks().FirstOrDefault(t => t.Id == taskId);
        if (task is null) return;

        var next = task.PriorityEnum.Next();
        var now = DateTimeOffset.UtcNow;
        task.Priority = (int)next;
        task.UpdatedAtUtc = now;
        task.Version += 1;

        _db.UpsertTask(task);
        _db.EnqueueSyncOp(new SyncMutationDto
        {
            EntityType = SyncEntityTypes.Task,
            EntityId = task.Id,
            Op = "upsert",
            ClientUpdatedAtUtc = now,
            ChangedFields = new List<string> { "priority" },
            Task = task
        });

        Reload();
        _sync.SchedulePush();
    }

    public void SaveTaskEdits(TaskDto edited, bool debounced = false)
    {
        var now = DateTimeOffset.UtcNow;
        edited.UpdatedAtUtc = now;
        edited.Version += 1;

        _db.UpsertTask(edited);
        _db.EnqueueSyncOp(new SyncMutationDto
        {
            EntityType = SyncEntityTypes.Task,
            EntityId = edited.Id,
            Op = "upsert",
            ClientUpdatedAtUtc = now,
            Task = edited
        });

        Reload();
        _sync.SchedulePush(debounced);
    }

    public void SnoozeTask(Guid taskId, int minutes)
    {
        var task = _db.GetTasks().FirstOrDefault(t => t.Id == taskId);
        if (task is null) return;

        task.ReminderConfig ??= ReminderConfig.ForPriority(task.PriorityEnum);
        task.ReminderConfig.SnoozedUntilUtc = DateTimeOffset.UtcNow.AddMinutes(minutes);
        SaveTaskEdits(task);
    }

    public void DeleteTask(Guid taskId)
    {
        var task = _db.GetTasks(includeDeleted: true).FirstOrDefault(t => t.Id == taskId);
        if (task is null) return;

        var now = DateTimeOffset.UtcNow;
        task.DeletedAtUtc = now;
        task.UpdatedAtUtc = now;
        task.Version += 1;

        _db.UpsertTask(task);
        _db.EnqueueSyncOp(new SyncMutationDto
        {
            EntityType = SyncEntityTypes.Task,
            EntityId = task.Id,
            Op = "delete",
            ClientUpdatedAtUtc = now,
            Task = task
        });

        if (_highlightedTaskId == taskId) _highlightedTaskId = null;
        Reload();
        _sync.SchedulePush();
    }

    public TagDto? CreateTag(string name, string colorHex)
    {
        var clean = name.Trim();
        if (string.IsNullOrEmpty(clean)) return null;

        var now = DateTimeOffset.UtcNow;
        var tag = new TagDto
        {
            Id = Guid.NewGuid(),
            Name = clean,
            Color = string.IsNullOrWhiteSpace(colorHex) ? "#727D8B" : colorHex.Trim(),
            UpdatedAtUtc = now,
            Version = 1
        };

        _db.UpsertTag(tag);
        _db.EnqueueSyncOp(new SyncMutationDto
        {
            EntityType = SyncEntityTypes.Tag,
            EntityId = tag.Id,
            Op = "upsert",
            ClientUpdatedAtUtc = now,
            Tag = tag
        });

        Reload();
        _sync.SchedulePush();
        return tag;
    }

    public void SetHighlightedTask(Guid? taskId)
    {
        _highlightedTaskId = taskId;
        Reload();
    }

    public void SaveSettings(LocalAppSettings settings, bool syncToServer = false)
    {
        _settings = settings;
        _db.SaveSettings(settings);
        OnPropertyChanged(nameof(Settings));
        OnPropertyChanged(nameof(IsTopMost));
        OnPropertyChanged(nameof(TopMostBrush));
        OnPropertyChanged(nameof(TopMostLabel));
        Reload();

        if (syncToServer && _sync.IsLoggedIn)
        {
            var dto = new UserSettingsDto
            {
                RepeatOverdueReminders = settings.RepeatOverdueReminders,
                ForceExpandOnReminder = settings.ForceExpandOnReminder,
                CompactTaskCount = settings.CompactTaskCount,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _db.EnqueueSyncOp(new SyncMutationDto
            {
                EntityType = SyncEntityTypes.Settings,
                EntityId = Guid.Empty,
                Op = "upsert",
                ClientUpdatedAtUtc = dto.UpdatedAtUtc,
                Settings = dto
            });
            _sync.SchedulePush();
        }
    }
}
