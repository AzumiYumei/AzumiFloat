using System.Windows;
using AzumiFloat.Windows.Data;
using AzumiFloat.Windows.Services;
using AzumiFloat.Windows.Sync;
using AzumiFloat.Windows.ViewModels;
using AzumiFloat.Windows.Views;

namespace AzumiFloat.Windows;

public partial class App : System.Windows.Application
{
    private LocalDatabase? _db;
    private SyncClient? _sync;
    private MainViewModel? _vm;
    private MainFloatWindow? _window;
    private TrayIconService? _tray;
    private ReminderService? _reminders;
    private Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "AzumiFloat_SingleInstance_Mutex", out var isNewInstance);
        if (!isNewInstance)
        {
            Shutdown();
            return;
        }

        _db = new LocalDatabase();
        _sync = new SyncClient(_db);
        _vm = new MainViewModel(_db, _sync);
        _window = new MainFloatWindow(_vm, _sync);

        var isSilentLaunch = e.Args.Any(a => string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase));

        _tray = new TrayIconService(_vm.Settings.TopMost, AutostartService.IsEnabled());
        _tray.ToggleExpandRequested += () => _window.ToggleExpandedFromExternal();
        _tray.CompactRequested += () => { _window.Show(); _window.ApplyMode(FloatMode.Compact); };
        _tray.DockRequested += () => { _window.Show(); _window.ApplyMode(FloatMode.Docked); };
        _tray.QuickAddRequested += () => _window.FocusQuickAddFromExternal();
        _tray.ToggleTopMostRequested += () =>
        {
            var s = _vm.Settings;
            s.TopMost = !s.TopMost;
            _vm.SaveSettings(s);
            _window.Topmost = s.TopMost;
            _tray.UpdateState(s.TopMost, AutostartService.IsEnabled(), _vm.IncompleteCount);
        };
        _tray.ToggleAutostartRequested += () =>
        {
            var next = !AutostartService.IsEnabled();
            AutostartService.SetEnabled(next);
            _tray.UpdateState(_vm.Settings.TopMost, next, _vm.IncompleteCount);
        };
        _tray.OpenSettingsRequested += () => _window.OpenSettingsFromExternal();
        _tray.ExitRequested += ExitApplication;

        _vm.CountOrStateChanged += () =>
            _tray.UpdateState(_vm.Settings.TopMost, AutostartService.IsEnabled(), _vm.IncompleteCount);

        _reminders = new ReminderService(
            _db,
            onReminderTriggered: (task, _) => _window.HighlightTaskFromReminder(task.Id, _vm.Settings.ForceExpandOnReminder),
            onCompleteFromPopup: id => _vm.ToggleComplete(id),
            onSnoozeFromPopup: (id, mins) => _vm.SnoozeTask(id, mins),
            onViewFromPopup: id => _window.ViewTaskFromReminder(id),
            onTaskReminderStateMutated: _ => _vm.Reload());

        if (isSilentLaunch)
        {
            // Boot silently docked without stealing focus
            _window.Show();
            _window.ApplyMode(FloatMode.Docked, persist: false);
        }
        else
        {
            _window.Show();
        }

        _tray.UpdateState(_vm.Settings.TopMost, AutostartService.IsEnabled(), _vm.IncompleteCount);
        _reminders.Start();
        _sync.Start();
    }

    private void ExitApplication()
    {
        _reminders?.Dispose();
        _sync?.Dispose();
        _tray?.Dispose();
        if (_window is not null)
        {
            _window.PrepareForExit();
            _window.Close();
        }
        _db?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
