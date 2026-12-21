using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Resources;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;

namespace CheatSheet.App.UI;

public sealed class TrayIconHost : IDisposable
{
    private const int MaxNotifyIconTextLength = 63;
    private const int IconSizePixels = 32;

    private readonly Icon _trayIcon;
    private readonly Font _boldMenuFont;
    private readonly ContextMenuStrip _contextMenu;
    private readonly ToolStripMenuItem _dashboardMenuItem;
    private readonly ToolStripMenuItem _captureMenuItem;
    private readonly ToolStripMenuItem _modeMenuItem;
    private readonly Dictionary<PromptMode, ToolStripMenuItem> _modeChoiceItems = [];
    private readonly ToolStripMenuItem _settingsMenuItem;
    private readonly ToolStripMenuItem _checkForUpdatesMenuItem;
    private readonly ToolStripMenuItem _exitMenuItem;
    private readonly NotifyIcon _notifyIcon;
    private bool _isDisposed;

    public TrayIconHost(HotkeyBinding captureHotkey, PromptMode initialPromptMode = PromptMode.StudySolver)
    {
        _trayIcon = CreateTrayIcon();
        _boldMenuFont = new Font(SystemFonts.MenuFont ?? SystemFonts.DefaultFont, FontStyle.Bold);
        _dashboardMenuItem = new ToolStripMenuItem("Open Dashboard")
        {
            Font = _boldMenuFont
        };
        _captureMenuItem = new ToolStripMenuItem();
        _modeMenuItem = new ToolStripMenuItem("Mode");
        foreach (PromptMode mode in Enum.GetValues<PromptMode>())
        {
            string modeLabel = PromptInstructionBuilder.GetDisplayLabels(mode).ModeName;
            var item = new ToolStripMenuItem(modeLabel)
            {
                Tag = mode,
                Checked = mode == initialPromptMode
            };
            item.Click += OnModeChoiceClicked;
            _modeChoiceItems[mode] = item;
            _modeMenuItem.DropDownItems.Add(item);
        }

        _settingsMenuItem = new ToolStripMenuItem("Settings…");
        _checkForUpdatesMenuItem = new ToolStripMenuItem("Check for Updates…");
        _exitMenuItem = new ToolStripMenuItem("Exit");

        _dashboardMenuItem.Click += OnDashboardMenuItemClicked;
        _captureMenuItem.Click += OnCaptureMenuItemClicked;
        _settingsMenuItem.Click += OnSettingsMenuItemClicked;
        _checkForUpdatesMenuItem.Click += OnCheckForUpdatesMenuItemClicked;
        _exitMenuItem.Click += OnExitMenuItemClicked;

        _contextMenu = new ContextMenuStrip();
        _contextMenu.Items.Add(_dashboardMenuItem);
        _contextMenu.Items.Add(_captureMenuItem);
        _contextMenu.Items.Add(_modeMenuItem);
        _contextMenu.Items.Add(_settingsMenuItem);
        _contextMenu.Items.Add(_checkForUpdatesMenuItem);
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add(_exitMenuItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            ContextMenuStrip = _contextMenu,
            Visible = true
        };
        _notifyIcon.DoubleClick += OnNotifyIconDoubleClicked;

        UpdateCaptureHotkeyLabel(captureHotkey);
        UpdatePromptMode(initialPromptMode);
    }

    public event EventHandler? DashboardRequested;
    public event EventHandler? CaptureClicked;
    public event EventHandler<PromptMode>? PromptModeRequested;
    public event EventHandler? SettingsClicked;
    public event EventHandler? CheckForUpdatesRequested;
    public event EventHandler? ExitClicked;

    public void UpdatePromptMode(PromptMode mode)
    {
        if (_isDisposed)
        {
            return;
        }

        foreach ((PromptMode itemMode, ToolStripMenuItem item) in _modeChoiceItems)
        {
            item.Checked = itemMode == mode;
        }
    }

    public void UpdateCaptureHotkeyLabel(HotkeyBinding captureHotkey)
    {
        if (_isDisposed)
        {
            return;
        }

        string formattedShortcut = HotkeyKeyCatalog.FormatBinding(captureHotkey);
        _captureMenuItem.Text = $"Capture ({formattedShortcut})";

        string tooltip = $"CheatSheet ({formattedShortcut})";
        _notifyIcon.Text = tooltip.Length <= MaxNotifyIconTextLength
            ? tooltip
            : tooltip[..MaxNotifyIconTextLength];
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.DoubleClick -= OnNotifyIconDoubleClicked;
        _dashboardMenuItem.Click -= OnDashboardMenuItemClicked;
        _captureMenuItem.Click -= OnCaptureMenuItemClicked;
        foreach (ToolStripMenuItem item in _modeChoiceItems.Values)
        {
            item.Click -= OnModeChoiceClicked;
        }
        _modeChoiceItems.Clear();
        _settingsMenuItem.Click -= OnSettingsMenuItemClicked;
        _checkForUpdatesMenuItem.Click -= OnCheckForUpdatesMenuItemClicked;
        _exitMenuItem.Click -= OnExitMenuItemClicked;

        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        _boldMenuFont.Dispose();
        _trayIcon.Dispose();
    }

    private void OnDashboardMenuItemClicked(object? sender, EventArgs e) =>
        DashboardRequested?.Invoke(this, EventArgs.Empty);

    private void OnCaptureMenuItemClicked(object? sender, EventArgs e) =>
        CaptureClicked?.Invoke(this, EventArgs.Empty);

    private void OnModeChoiceClicked(object? sender, EventArgs e)
    {
        if (sender is ToolStripMenuItem { Tag: PromptMode mode })
        {
            PromptModeRequested?.Invoke(this, mode);
        }
    }

    private void OnSettingsMenuItemClicked(object? sender, EventArgs e) =>
        SettingsClicked?.Invoke(this, EventArgs.Empty);

    private void OnCheckForUpdatesMenuItemClicked(object? sender, EventArgs e) =>
        CheckForUpdatesRequested?.Invoke(this, EventArgs.Empty);

    private void OnExitMenuItemClicked(object? sender, EventArgs e) =>
        ExitClicked?.Invoke(this, EventArgs.Empty);

    private void OnNotifyIconDoubleClicked(object? sender, EventArgs e) =>
        DashboardRequested?.Invoke(this, EventArgs.Empty);

    private static Icon CreateTrayIcon()
    {
        return TryLoadEmbeddedTrayIcon() ?? CreateFallbackTrayIcon();
    }

    private static Icon? TryLoadEmbeddedTrayIcon()
    {
        try
        {
            var iconUri = new Uri("pack://application:,,,/Assets/CheatSheet.ico", UriKind.Absolute);
            StreamResourceInfo? resourceInfo = System.Windows.Application.GetResourceStream(iconUri);
            if (resourceInfo is null)
            {
                return null;
            }

            using Stream resourceStream = resourceInfo.Stream;
            return new Icon(resourceStream, new Size(IconSizePixels, IconSizePixels));
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or ArgumentException)
        {
            return null;
        }
    }

    private static Icon CreateFallbackTrayIcon()
    {
        using var bitmap = new Bitmap(IconSizePixels, IconSizePixels);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);

            DrawBadgeBackground(graphics);
            DrawSelectionReticle(graphics);
        }

        IntPtr hIcon = bitmap.GetHicon();
        try
        {
            using Icon temporaryIcon = Icon.FromHandle(hIcon);
            return (Icon)temporaryIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static void DrawBadgeBackground(Graphics graphics)
    {
        using GraphicsPath badgePath = CreateRoundedRectanglePath(new RectangleF(1, 1, 29, 29), radius: 7);
        using var fillBrush = new SolidBrush(Color.FromArgb(0x14, 0x18, 0x20));
        using var borderPen = new Pen(Color.FromArgb(0x2A, 0x34, 0x44), 1.5f);

        graphics.FillPath(fillBrush, badgePath);
        graphics.DrawPath(borderPen, badgePath);
    }

    private static void DrawSelectionReticle(Graphics graphics)
    {
        Color cyanAccent = Color.FromArgb(0x38, 0xBD, 0xF8);
        using var subtleFill = new SolidBrush(Color.FromArgb(0x28, 0x38, 0xBD, 0xF8));
        using var reticlePen = new Pen(cyanAccent, 2.2f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        graphics.FillRectangle(subtleFill, 8, 8, 15, 15);

        const float min = 7f;
        const float max = 24f;
        const float arm = 5f;

        // Top-left corner bracket
        graphics.DrawLine(reticlePen, min, min + arm, min, min);
        graphics.DrawLine(reticlePen, min, min, min + arm, min);

        // Top-right corner bracket
        graphics.DrawLine(reticlePen, max - arm, min, max, min);
        graphics.DrawLine(reticlePen, max, min, max, min + arm);

        // Bottom-left corner bracket
        graphics.DrawLine(reticlePen, min, max - arm, min, max);
        graphics.DrawLine(reticlePen, min, max, min + arm, max);

        // Bottom-right corner bracket
        graphics.DrawLine(reticlePen, max - arm, max, max, max);
        graphics.DrawLine(reticlePen, max, max, max, max - arm);

        using var centerBrush = new SolidBrush(cyanAccent);
        graphics.FillEllipse(centerBrush, 13.5f, 13.5f, 4f, 4f);
    }

    private static GraphicsPath CreateRoundedRectanglePath(RectangleF bounds, float radius)
    {
        float diameter = radius * 2f;
        var path = new GraphicsPath();

        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
