using System.Windows.Threading;
using AzumiFloat.Shared.Logic;
using AzumiFloat.Shared.Models;
using AzumiFloat.Windows.Data;
using AzumiFloat.Windows.Views;

namespace AzumiFloat.Windows.Services;

public sealed class ReminderService : IDisposable
{
    private readonly LocalDatabase _db;
    private readonly DispatcherTimer _timer;
    private readonly Action<TaskDto, string> _onReminderTriggered;
    private readonly Action<Guid> _onCompleteFromPopup;
    private readonly Action<Guid, int> _onSnoozeFromPopup;
    private readonly Action<Guid> _onViewFromPopup;
    private readonly Action<TaskDto> _onTaskReminderStateMutated;

    private ReminderPopupWindow? _activePopup;

    public ReminderService(
        LocalDatabase db,
        Action<TaskDto, string> onReminderTriggered,
        Action<Guid> onCompleteFromPopup,
        Action<Guid, int> onSnoozeFromPopup,
        Action<Guid> onViewFromPopup,
        Action<TaskDto> onTaskReminderStateMutated)
    {
        _db = db;
        _onReminderTriggered = onReminderTriggered;
        _onCompleteFromPopup = onCompleteFromPopup;
        _onSnoozeFromPopup = onSnoozeFromPopup;
        _onViewFromPopup = onViewFromPopup;
        _onTaskReminderStateMutated = onTaskReminderStateMutated;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timer.Tick += (_, _) => CheckNow(isStartupCheck: false);
    }

    public void Start()
    {
        CheckNow(isStartupCheck: true);
        _timer.Start();
    }

    public void CheckNow(bool isStartupCheck)
    {
        var now = DateTimeOffset.UtcNow;
        var settings = _db.LoadSettings();
        var tasks = _db.GetSortedIncompleteTasks();

        foreach (var task in tasks)
        {
            var trigger = ReminderEvaluator.Evaluate(task, now, settings.RepeatOverdueReminders, isStartupCheck);
            if (trigger.Kind == ReminderTriggerKind.None) continue;

            ReminderEvaluator.MarkTriggered(task, trigger, now);
            _db.UpsertTask(task);
            _onTaskReminderStateMutated(task);
            _onReminderTriggered(task, trigger.Summary);
            ShowPopup(task, trigger.Summary);
            // Only show one popup at a time to avoid notification flooding
            break;
        }
    }

    private void ShowPopup(TaskDto task, string summary)
    {
        try
        {
            _activePopup?.Close();
        }
        catch { }

        var popup = new ReminderPopupWindow(task, summary);
        popup.CompleteRequested += _onCompleteFromPopup;
        popup.SnoozeRequested += _onSnoozeFromPopup;
        popup.ViewRequested += _onViewFromPopup;
        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activePopup, popup)) _activePopup = null;
        };
        _activePopup = popup;
        popup.Show();
    }

    public void Dispose()
    {
        _timer.Stop();
        try
        {
            _activePopup?.Close();
        }
        catch { }
    }
}
