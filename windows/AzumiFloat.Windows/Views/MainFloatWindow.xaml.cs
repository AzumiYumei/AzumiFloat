using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AzumiFloat.Shared.Models;
using AzumiFloat.Windows.Data;
using AzumiFloat.Windows.Services;
using AzumiFloat.Windows.Sync;
using AzumiFloat.Windows.ViewModels;

namespace AzumiFloat.Windows.Views;

public partial class MainFloatWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly SyncClient _sync;
    private readonly WindowController _controller;

    private FloatMode _mode = FloatMode.Expanded;
    private TaskDto? _editingTask;
    private bool _suppressEditEvents;
    private bool _isExiting;
    private System.Windows.Point _dockMouseDownScreen;

    public MainFloatWindow(MainViewModel vm, SyncClient sync)
    {
        InitializeComponent();
        _vm = vm;
        _sync = sync;
        DataContext = _vm;

        _controller = new WindowController(
            this,
            () => _mode,
            () => _vm.Settings.AutoHideOnFullscreen);

        _controller.ToggleHotkeyPressed += ToggleExpandedFromExternal;
        _controller.QuickAddHotkeyPressed += FocusQuickAddFromExternal;
        _controller.PositionChanged += OnWindowPositionChanged;

        Loaded += OnWindowLoaded;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        var settings = _vm.Settings;
        Opacity = Math.Clamp(settings.Opacity, 0.7, 1.0);
        _controller.SetTopMost(settings.TopMost);

        var work = SystemParameters.WorkArea;
        if (settings.ExpandedLeft is not { } savedLeft || !double.IsFinite(savedLeft) || savedLeft < -5000)
        {
            Left = work.Right - settings.ExpandedWidth - 18;
            Top = Math.Max(work.Top + 40, settings.ExpandedTop);
        }
        else
        {
            Left = savedLeft;
            Top = settings.ExpandedTop;
        }

        ApplyMode(settings.LastMode, persist: false);
        _controller.SnapToMonitorEdges(persist: false);
        _controller.StartMonitoring();
    }

    public void PrepareForExit() => _isExiting = true;

    public void ApplyMode(FloatMode target, bool persist = true)
    {
        _mode = target;
        ExpandedRoot.Visibility = target == FloatMode.Expanded ? Visibility.Visible : Visibility.Collapsed;
        CompactRoot.Visibility = target == FloatMode.Compact ? Visibility.Visible : Visibility.Collapsed;
        DockedRoot.Visibility = target == FloatMode.Docked ? Visibility.Visible : Visibility.Collapsed;

        var settings = _vm.Settings;
        var work = _controller.GetCurrentMonitorWorkAreaDip();

        switch (target)
        {
            case FloatMode.Expanded:
                MinWidth = 290;
                MinHeight = 320;
                Width = Math.Clamp(settings.ExpandedWidth, 290, 560);
                Height = Math.Clamp(settings.ExpandedHeight, 320, 900);
                if (settings.DockSide == "Left")
                {
                    var leftVal = settings.ExpandedLeft is { } l && double.IsFinite(l) ? l : work.Left + 8;
                    Left = Math.Max(work.Left + 8, leftVal);
                }
                else
                {
                    var rightVal = settings.ExpandedLeft is { } r && double.IsFinite(r) ? r : work.Right - Width - 16;
                    Left = Math.Min(work.Right - Width - 8, rightVal);
                }
                _vm.HasPendingReminder = false;
                break;

            case FloatMode.Compact:
                MinWidth = 220;
                MinHeight = 120;
                Width = 250;
                var compactCount = Math.Clamp(settings.CompactTaskCount, 1, 3);
                Height = 58 + Math.Max(1, Math.Min(compactCount, _vm.CompactTasks.Count)) * 48;
                Left = settings.DockSide == "Left" ? work.Left + 10 : work.Right - Width - 10;
                break;

            case FloatMode.Docked:
                MinWidth = 36;
                MinHeight = 76;
                Width = 40;
                Height = 78;
                Left = settings.DockSide == "Left" ? work.Left : work.Right - Width;
                Top = Math.Clamp(Top, work.Top + 40, Math.Max(work.Top + 40, work.Bottom - Height - 40));
                break;
        }

        if (persist)
        {
            settings.LastMode = target;
            _vm.SaveSettings(settings);
        }

        _controller.SetTopMost(settings.TopMost);
    }

    public void ToggleExpandedFromExternal()
    {
        if (!IsVisible)
        {
            Show();
            ApplyMode(FloatMode.Expanded);
            return;
        }

        if (_mode == FloatMode.Expanded)
        {
            ApplyMode(FloatMode.Docked);
        }
        else
        {
            ApplyMode(FloatMode.Expanded);
        }
    }

    public void FocusQuickAddFromExternal()
    {
        Show();
        ApplyMode(FloatMode.Expanded);
        CloseOverlays();
        _controller.ActivateForEditing();
        QuickAddBox.Focus();
        Keyboard.Focus(QuickAddBox);
    }

    public void OpenSettingsFromExternal()
    {
        Show();
        ApplyMode(FloatMode.Expanded);
        OpenSettings();
    }

    public void HighlightTaskFromReminder(Guid taskId, bool forceExpand)
    {
        _vm.SetHighlightedTask(taskId);
        if (_mode == FloatMode.Docked)
        {
            _vm.HasPendingReminder = true;
            if (forceExpand)
            {
                Show();
                ApplyMode(FloatMode.Expanded);
            }
        }
    }

    public void ViewTaskFromReminder(Guid taskId)
    {
        Show();
        ApplyMode(FloatMode.Expanded);
        _vm.SetHighlightedTask(taskId);
        var task = _vm.IncompleteTasks.FirstOrDefault(t => t.Id == taskId)?.Model;
        if (task is not null)
        {
            OpenEditor(task);
        }
    }

    private void OnWindowPositionChanged(double left, double top, double width, double height, string side)
    {
        var s = _vm.Settings;
        s.DockSide = side;
        if (_mode == FloatMode.Expanded)
        {
            s.ExpandedLeft = left;
            s.ExpandedTop = top;
            s.ExpandedWidth = width;
            s.ExpandedHeight = height;
        }
        _vm.SaveSettings(s);
    }

    private void DragHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && e.Source is not Button)
        {
            DragMove();
            _controller.SnapToMonitorEdges(persist: true);
        }
    }

    private void DockedPill_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dockMouseDownScreen = PointToScreen(e.GetPosition(this));
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void DockedPill_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var upScreen = PointToScreen(e.GetPosition(this));
        var moved = (upScreen - _dockMouseDownScreen).Length;
        var side = _controller.SnapToMonitorEdges(persist: true);
        var s = _vm.Settings;
        s.DockSide = side;
        _vm.SaveSettings(s);

        if (moved < 6)
        {
            ApplyMode(FloatMode.Expanded);
        }
    }

    private void TopMostBtn_Click(object sender, RoutedEventArgs e)
    {
        var s = _vm.Settings;
        s.TopMost = !s.TopMost;
        _controller.SetTopMost(s.TopMost);
        _vm.SaveSettings(s);
    }

    private void SwitchToCompact_Click(object sender, RoutedEventArgs e) => ApplyMode(FloatMode.Compact);
    private void SwitchToDocked_Click(object sender, RoutedEventArgs e) => ApplyMode(FloatMode.Docked);
    private void SwitchToExpanded_Click(object sender, RoutedEventArgs e) => ApplyMode(FloatMode.Expanded);

    private void TagFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is TagChipVm chip)
        {
            _vm.SetTagFilter(chip.Id);
        }
    }

    private void CompleteTask_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button btn && btn.Tag is Guid id)
        {
            _vm.ToggleComplete(id);
        }
    }

    private void DeleteTask_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button btn && btn.Tag is Guid id)
        {
            _vm.DeleteTask(id);
        }
    }

    private void PriorityStrip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement el && el.Tag is Guid id)
        {
            _vm.CycleTaskPriority(id);
        }
    }

    private void TaskRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border border && border.Tag is TaskItemVm item)
        {
            OpenEditor(item.Model);
        }
    }

    private void CtxCyclePriority_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.CommandParameter is Guid id) _vm.CycleTaskPriority(id);
    }

    private void CtxSnooze30_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.CommandParameter is Guid id) _vm.SnoozeTask(id, 30);
    }

    private void CtxComplete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.CommandParameter is Guid id) _vm.ToggleComplete(id);
    }

    private void CtxDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.CommandParameter is Guid id) _vm.DeleteTask(id);
    }

    private void ToggleCompleted_Click(object sender, RoutedEventArgs e) =>
        _vm.ShowCompleted = !_vm.ShowCompleted;

    private void UndoBtn_Click(object sender, RoutedEventArgs e) => _vm.UndoLastComplete();

    private void QuickAddPriority_Click(object sender, RoutedEventArgs e) => _vm.CycleQuickAddPriority();

    private void Input_GotFocus(object sender, RoutedEventArgs e) => _controller.ActivateForEditing();

    private void QuickAddBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _vm.QuickAddTask();
            e.Handled = true;
        }
    }

    private void QuickAddSubmit_Click(object sender, RoutedEventArgs e) => _vm.QuickAddTask();

    // --- Task Editor ---
    private void OpenEditor(TaskDto task)
    {
        _controller.ActivateForEditing();
        _editingTask = task;
        _suppressEditEvents = true;

        EditTitleBox.Text = task.Title;
        EditNotesBox.Text = task.Notes ?? string.Empty;
        EditDeadlineBox.Text = task.DeadlineUtc.HasValue
            ? task.DeadlineUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : string.Empty;
        EditReminderEnabledBox.IsChecked = task.ReminderConfig?.Enabled ?? true;
        HighlightPriorityButtons(task.Priority);
        RebuildEditTags();

        TaskListPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        EditorPanel.Visibility = Visibility.Visible;
        _suppressEditEvents = false;
    }

    private void CloseEditor_Click(object sender, RoutedEventArgs e) => CloseOverlays();

    private void CloseOverlays()
    {
        _editingTask = null;
        EditorPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        TaskListPanel.Visibility = Visibility.Visible;
    }

    private void HighlightPriorityButtons(int priority)
    {
        EditPrioHighBtn.BorderBrush = BrushHelper.Get(priority == 3 ? ColorTokens.PriorityHigh : ColorTokens.Border);
        EditPrioMedBtn.BorderBrush = BrushHelper.Get(priority == 2 ? ColorTokens.PriorityMedium : ColorTokens.Border);
        EditPrioLowBtn.BorderBrush = BrushHelper.Get(priority == 1 ? ColorTokens.PriorityLow : ColorTokens.Border);
    }

    private void EditTitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEditEvents || _editingTask is null) return;
        _editingTask.Title = EditTitleBox.Text.Trim();
        _vm.SaveTaskEdits(_editingTask, debounced: true);
    }

    private void EditNotesBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEditEvents || _editingTask is null) return;
        _editingTask.Notes = string.IsNullOrWhiteSpace(EditNotesBox.Text) ? null : EditNotesBox.Text;
        _vm.SaveTaskEdits(_editingTask, debounced: true);
    }

    private void EditPrio_Click(object sender, RoutedEventArgs e)
    {
        if (_editingTask is null || sender is not Button btn || !int.TryParse(btn.Tag?.ToString(), out var prio)) return;
        _editingTask.Priority = prio;
        HighlightPriorityButtons(prio);
        _vm.SaveTaskEdits(_editingTask);
    }

    private void EditDeadlineBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_suppressEditEvents || _editingTask is null) return;
        var raw = EditDeadlineBox.Text.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            _editingTask.DeadlineUtc = null;
            _vm.SaveTaskEdits(_editingTask);
            return;
        }

        if (DateTime.TryParseExact(raw, new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd", "yyyy/MM/dd HH:mm", "MM-dd HH:mm" },
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var localDt))
        {
            _editingTask.DeadlineUtc = new DateTimeOffset(localDt).ToUniversalTime();
            _editingTask.ReminderConfig.DueReminderFired = false;
            _editingTask.ReminderConfig.FiredLeadMinutes.Clear();
            _vm.SaveTaskEdits(_editingTask);
        }
    }

    private void SetPresetDeadline(DateTimeOffset localTime)
    {
        if (_editingTask is null) return;
        _suppressEditEvents = true;
        EditDeadlineBox.Text = localTime.ToString("yyyy-MM-dd HH:mm");
        _suppressEditEvents = false;
        _editingTask.DeadlineUtc = localTime.ToUniversalTime();
        _editingTask.ReminderConfig.DueReminderFired = false;
        _editingTask.ReminderConfig.FiredLeadMinutes.Clear();
        _vm.SaveTaskEdits(_editingTask);
    }

    private void PresetToday18_Click(object sender, RoutedEventArgs e) =>
        SetPresetDeadline(new DateTimeOffset(DateTime.Today.AddHours(18)));

    private void PresetTomorrow10_Click(object sender, RoutedEventArgs e) =>
        SetPresetDeadline(new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(10)));

    private void PresetPlus1h_Click(object sender, RoutedEventArgs e) =>
        SetPresetDeadline(DateTimeOffset.Now.AddHours(1));

    private void PresetClearDeadline_Click(object sender, RoutedEventArgs e)
    {
        if (_editingTask is null) return;
        _suppressEditEvents = true;
        EditDeadlineBox.Text = string.Empty;
        _suppressEditEvents = false;
        _editingTask.DeadlineUtc = null;
        _vm.SaveTaskEdits(_editingTask);
    }

    private void RebuildEditTags()
    {
        EditTagsWrap.Children.Clear();
        if (_editingTask is null) return;

        foreach (var tag in _vm.AllTags)
        {
            var isAssigned = _editingTask.TagIds.Contains(tag.Id);
            var cb = new CheckBox
            {
                Content = tag.Name,
                IsChecked = isAssigned,
                Style = (Style)FindResource("DarkCheckBox"),
                Margin = new Thickness(0, 0, 10, 6),
                Tag = tag.Id
            };
            cb.Click += (_, _) =>
            {
                if (_editingTask is null) return;
                if (cb.IsChecked == true)
                {
                    if (!_editingTask.TagIds.Contains(tag.Id)) _editingTask.TagIds.Add(tag.Id);
                }
                else
                {
                    _editingTask.TagIds.Remove(tag.Id);
                }
                _vm.SaveTaskEdits(_editingTask);
            };
            EditTagsWrap.Children.Add(cb);
        }
    }

    private void AddTagBtn_Click(object sender, RoutedEventArgs e)
    {
        var palette = new[] { "#D47A79", "#C6A66C", "#6DA982", "#6A94B8", "#9B86B8", "#727D8B" };
        var color = palette[_vm.AllTags.Count % palette.Length];
        var created = _vm.CreateTag(NewTagNameBox.Text, color);
        if (created is not null && _editingTask is not null)
        {
            NewTagNameBox.Text = string.Empty;
            _editingTask.TagIds.Add(created.Id);
            _vm.SaveTaskEdits(_editingTask);
            RebuildEditTags();
        }
    }

    private void EditReminderChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEditEvents || _editingTask is null) return;
        _editingTask.ReminderConfig ??= ReminderConfig.ForPriority(_editingTask.PriorityEnum);
        _editingTask.ReminderConfig.Enabled = EditReminderEnabledBox.IsChecked == true;
        _vm.SaveTaskEdits(_editingTask);
    }

    private void EditorComplete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingTask is null) return;
        var id = _editingTask.Id;
        CloseOverlays();
        _vm.ToggleComplete(id);
    }

    private void EditorDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingTask is null) return;
        var id = _editingTask.Id;
        CloseOverlays();
        _vm.DeleteTask(id);
    }

    // --- Settings ---
    private void SettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsPanel.Visibility == Visibility.Visible)
        {
            CloseOverlays();
        }
        else
        {
            OpenSettings();
        }
    }

    private void OpenSettings()
    {
        _controller.ActivateForEditing();
        var s = _vm.Settings;
        SetTopMostBox.IsChecked = s.TopMost;
        SetAutostartBox.IsChecked = AutostartService.IsEnabled();
        SetAutoHideBlurBox.IsChecked = s.AutoHideOnBlur;
        SetAutoHideFsBox.IsChecked = s.AutoHideOnFullscreen;
        OpacitySlider.Value = Math.Clamp(s.Opacity, 0.7, 1.0);
        OpacityLabel.Text = $"透明度 {(int)Math.Round(OpacitySlider.Value * 100)}%";
        SetRepeatRemindBox.IsChecked = s.RepeatOverdueReminders;
        SetForceExpandBox.IsChecked = s.ForceExpandOnReminder;
        ServerUrlBox.Text = s.ServerUrl;
        UsernameBox.Text = s.Username ?? string.Empty;
        AuthMessageText.Text = _sync.StatusText;

        TaskListPanel.Visibility = Visibility.Collapsed;
        EditorPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Visible;
    }

    private void CloseSettings_Click(object sender, RoutedEventArgs e) => CloseOverlays();

    private void SettingCheck_Click(object sender, RoutedEventArgs e)
    {
        var s = _vm.Settings;
        s.TopMost = SetTopMostBox.IsChecked == true;
        s.AutoHideOnBlur = SetAutoHideBlurBox.IsChecked == true;
        s.AutoHideOnFullscreen = SetAutoHideFsBox.IsChecked == true;
        s.RepeatOverdueReminders = SetRepeatRemindBox.IsChecked == true;
        s.ForceExpandOnReminder = SetForceExpandBox.IsChecked == true;
        _controller.SetTopMost(s.TopMost);
        _vm.SaveSettings(s, syncToServer: true);
    }

    private void SettingAutostart_Click(object sender, RoutedEventArgs e)
    {
        AutostartService.SetEnabled(SetAutostartBox.IsChecked == true);
        _vm.Reload();
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        Opacity = e.NewValue;
        OpacityLabel.Text = $"透明度 {(int)Math.Round(e.NewValue * 100)}%";
        var s = _vm.Settings;
        s.Opacity = e.NewValue;
        _vm.SaveSettings(s);
    }

    private async void LoginBtn_Click(object sender, RoutedEventArgs e)
    {
        AuthMessageText.Text = "正在登录...";
        var (ok, msg) = await _sync.LoginAsync(ServerUrlBox.Text, UsernameBox.Text, PasswordBox.Password);
        AuthMessageText.Text = msg;
        if (ok) PasswordBox.Password = string.Empty;
    }

    private async void RegisterBtn_Click(object sender, RoutedEventArgs e)
    {
        AuthMessageText.Text = "正在注册...";
        var (ok, msg) = await _sync.RegisterAsync(ServerUrlBox.Text, UsernameBox.Text, PasswordBox.Password);
        AuthMessageText.Text = msg;
        if (ok) PasswordBox.Password = string.Empty;
    }

    private async void SyncNowBtn_Click(object sender, RoutedEventArgs e)
    {
        await _sync.SyncNowAsync();
        AuthMessageText.Text = _sync.StatusText;
    }

    private void LogoutBtn_Click(object sender, RoutedEventArgs e)
    {
        _sync.Logout();
        AuthMessageText.Text = _sync.StatusText;
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (_vm.Settings.AutoHideOnBlur && _mode == FloatMode.Expanded && SettingsPanel.Visibility != Visibility.Visible)
        {
            ApplyMode(FloatMode.Docked);
        }
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        _controller.Dispose();
    }
}
