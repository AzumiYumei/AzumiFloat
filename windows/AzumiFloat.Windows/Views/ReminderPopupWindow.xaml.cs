using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using AzumiFloat.Shared.Models;
using AzumiFloat.Windows.Interop;

namespace AzumiFloat.Windows.Views;

public partial class ReminderPopupWindow : Window
{
    private readonly Guid _taskId;
    private readonly DispatcherTimer _autoCloseTimer;

    public event Action<Guid>? CompleteRequested;
    public event Action<Guid, int>? SnoozeRequested;
    public event Action<Guid>? ViewRequested;

    public ReminderPopupWindow(TaskDto task, string summary)
    {
        InitializeComponent();
        _taskId = task.Id;

        var accent = BrushHelper.Get(task.PriorityEnum.ToColorHex());
        AccentBar.Background = accent;
        TitleText.Text = task.Title;
        MetaText.Text = $"{task.PriorityEnum.ToDisplayName()}优先级 · {summary}";
        MetaText.Foreground = accent;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            style |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(style));
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        };

        Loaded += (_, _) =>
        {
            var work = SystemParameters.WorkArea;
            Left = work.Right - ActualWidth - 12;
            Top = work.Bottom - ActualHeight - 12;
        };

        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(18) };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            Close();
        };
        _autoCloseTimer.Start();
    }

    private void CompleteBtn_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        CompleteRequested?.Invoke(_taskId);
        Close();
    }

    private void SnoozeBtn_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        SnoozeRequested?.Invoke(_taskId, 10);
        Close();
    }

    private void ViewBtn_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        ViewRequested?.Invoke(_taskId);
        Close();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        Close();
    }
}
