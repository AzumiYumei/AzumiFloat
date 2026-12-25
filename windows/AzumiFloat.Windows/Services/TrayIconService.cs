using System.Drawing;
using System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace AzumiFloat.Windows.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _topMostItem;
    private readonly Forms.ToolStripMenuItem _autostartItem;
    private readonly Icon _icon;

    public event Action? ToggleExpandRequested;
    public event Action? CompactRequested;
    public event Action? DockRequested;
    public event Action? QuickAddRequested;
    public event Action? ToggleTopMostRequested;
    public event Action? ToggleAutostartRequested;
    public event Action? OpenSettingsRequested;
    public event Action? ExitRequested;

    public TrayIconService(bool initialTopMost, bool initialAutostart)
    {
        _icon = LoadAppIcon();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("展开浮窗", null, (_, _) => ToggleExpandRequested?.Invoke());
        menu.Items.Add("紧凑模式", null, (_, _) => CompactRequested?.Invoke());
        menu.Items.Add("边缘收纳", null, (_, _) => DockRequested?.Invoke());
        menu.Items.Add("快速添加 (Ctrl+Alt+N)", null, (_, _) => QuickAddRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());

        _topMostItem = new Forms.ToolStripMenuItem("窗口置顶") { Checked = initialTopMost };
        _topMostItem.Click += (_, _) => ToggleTopMostRequested?.Invoke();
        menu.Items.Add(_topMostItem);

        _autostartItem = new Forms.ToolStripMenuItem("开机自启动") { Checked = initialAutostart };
        _autostartItem.Click += (_, _) => ToggleAutostartRequested?.Invoke();
        menu.Items.Add(_autostartItem);

        menu.Items.Add("设置", null, (_, _) => OpenSettingsRequested?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 Azumi Float", null, (_, _) => ExitRequested?.Invoke());

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "Azumi Float · 桌面待办浮窗",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                ToggleExpandRequested?.Invoke();
            }
        };
    }

    public void UpdateState(bool topMost, bool autostart, int incompleteCount)
    {
        _topMostItem.Checked = topMost;
        _autostartItem.Checked = autostart;
        _notifyIcon.Text = incompleteCount > 0
            ? $"Azumi Float · {incompleteCount} 项未完成"
            : "Azumi Float · 全部已完成";
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (info?.Stream is not null)
            {
                using var stream = info.Stream;
                return new Icon(stream, new Size(32, 32));
            }
        }
        catch { }

        try
        {
            if (!string.IsNullOrEmpty(Environment.ProcessPath))
            {
                var extracted = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
                if (extracted is not null) return extracted;
            }
        }
        catch { }

        return CreateMinimalIcon();
    }

    private static Icon CreateMinimalIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(0x22, 0x25, 0x2A));
            using var borderPen = new Pen(Color.FromArgb(0x45, 0x4B, 0x56), 2f);
            using var path = RoundedRect(new Rectangle(2, 2, 28, 28), 7);
            g.FillPath(bgBrush, path);
            g.DrawPath(borderPen, path);

            // Minimal check mark in soft coral-accent
            using var checkPen = new Pen(Color.FromArgb(0xD4, 0x7A, 0x79), 3.2f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            g.DrawLines(checkPen, new[]
            {
                new Point(9, 16),
                new Point(14, 21),
                new Point(23, 11)
            });
        }

        var hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    private static GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _icon.Dispose();
    }
}
