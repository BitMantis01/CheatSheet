using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Threading;
using CheatSheet.App.Platform;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfGeometry = System.Windows.Media.Geometry;
using WpfRoutedEventArgs = System.Windows.RoutedEventArgs;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfThickness = System.Windows.Thickness;
using WpfVisibility = System.Windows.Visibility;
using WpfWindow = System.Windows.Window;
using WpfWindowState = System.Windows.WindowState;

namespace CheatSheet.App.UI;

public partial class MainWindow : WpfWindow
{
    private const double MaximizedFrameInset = 7;

    private static readonly WpfBrush FallbackActiveDotBrush = CreateFrozenBrush(0xFB, 0xBF, 0x24);
    private static readonly WpfBrush FallbackInactiveDotBrush = CreateFrozenBrush(0x64, 0x74, 0x8B);
    private static readonly WpfBrush FallbackActiveTextBrush = CreateFrozenBrush(0xE2, 0xE8, 0xF0);
    private static readonly WpfBrush FallbackInactiveTextBrush = CreateFrozenBrush(0x64, 0x74, 0x8B);
    private static readonly WpfGeometry MaximizeGlyphGeometry = CreateFrozenGeometry("M 0.5 0.5 H 9.5 V 9.5 H 0.5 Z");
    private static readonly WpfGeometry RestoreGlyphGeometry = CreateFrozenGeometry("M 2.5 2.5 V 0.5 H 9.5 V 7.5 H 7.5 M 0.5 2.5 H 7.5 V 9.5 H 0.5 Z");

    private readonly SessionController _sessionController;
    private readonly IPromptHistoryStore _historyStore;
    private readonly IAppLogger _logger;
    private readonly Action<AppSettings> _onSettingsSaved;

    private bool _allowRealClose;
    private bool _isSyncingMode;

    public MainWindow(
        SessionController sessionController,
        IPromptHistoryStore historyStore,
        IAppLogger logger,
        string logDirectoryPath,
        ISecretProtector secretProtector,
        IOverlayPresenter overlayPresenter,
        IStartupRegistrationService startupRegistrationService,
        IAppUpdateService updateService,
        IUpdateInstaller updateInstaller,
        Action<AppSettings> onSettingsSaved,
        string currentVersion = "1.1.0",
        IAiVisionClient? aiVisionClient = null)
    {
        _sessionController = sessionController ?? throw new ArgumentNullException(nameof(sessionController));
        _historyStore = historyStore ?? throw new ArgumentNullException(nameof(historyStore));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _onSettingsSaved = onSettingsSaved ?? throw new ArgumentNullException(nameof(onSettingsSaved));
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectoryPath);
        ArgumentNullException.ThrowIfNull(secretProtector);
        ArgumentNullException.ThrowIfNull(overlayPresenter);
        ArgumentNullException.ThrowIfNull(startupRegistrationService);
        ArgumentNullException.ThrowIfNull(updateService);
        ArgumentNullException.ThrowIfNull(updateInstaller);

        InitializeComponent();

        VersionLabelText.Text = FormatVersionTag(currentVersion);
        PromptModeComboBox.ItemsSource = PromptModeOption.All;

        HistoryViewControl.EntryCountChanged += OnHistoryEntryCountChanged;
        HistoryViewControl.Initialize(
            _historyStore,
            _logger,
            entry => _sessionController.ShowHistoryEntryOnOverlay(entry));

        LogsViewControl.Initialize(_logger, logDirectoryPath);

        SettingsViewControl.Initialize(
            _sessionController.CurrentSettings,
            secretProtector,
            overlayPresenter,
            startupRegistrationService,
            HandleSettingsSavedFromView,
            _logger,
            aiVisionClient);

        UpdatesViewControl.UpdateAvailableDetected += OnUpdateAvailableDetected;
        UpdatesViewControl.Initialize(
            updateService,
            updateInstaller,
            () => _sessionController.CurrentSettings,
            ShowSettingsSystemTab,
            _logger);

        RefreshRailStatus(_sessionController.CurrentSettings);
        _sessionController.SettingsChanged += OnSessionSettingsChanged;
    }

    public void ShowHistoryView() =>
        MarshalToUi(() =>
        {
            HistoryNavRadio.IsChecked = true;
            DisplayActiveView();
        });

    public void ShowLogsView() =>
        MarshalToUi(() =>
        {
            LogsNavRadio.IsChecked = true;
            DisplayActiveView();
        });

    public void ShowSettingsView() =>
        MarshalToUi(() =>
        {
            _sessionController.DismissActiveOverlay();
            SettingsNavRadio.IsChecked = true;
            DisplayActiveView();
        });

    public void ShowUpdatesView() =>
        MarshalToUi(() =>
        {
            UpdatesNavRadio.IsChecked = true;
            DisplayActiveView();
        });

    public void ShowUpdatesViewAndCheck() =>
        MarshalToUi(() =>
        {
            UpdatesNavRadio.IsChecked = true;
            DisplayActiveView();
            UpdatesViewControl.StartCheckIfIdle();
        });

    public void ShowFirstRunSetupNotice() =>
        MarshalToUi(() =>
        {
            SettingsViewControl.ShowFirstRunSetupNotice();
            SettingsViewControl.ShowAiRoutingTab();
            SettingsNavRadio.IsChecked = true;
            DisplayActiveView();
        });

    public void HighlightAvailableUpdate(string latestVersion) =>
        MarshalToUi(() =>
        {
            UpdatesAvailableDot.Visibility = WpfVisibility.Visible;
            UpdatesNavRadio.ToolTip = $"Update available: {FormatVersionTag(latestVersion)}";
        });

    public void CacheUpdateCheckResult(UpdateCheckResult result) =>
        MarshalToUi(() =>
        {
            UpdatesViewControl.ApplyCachedResult(result);
            if (result.Status == UpdateCheckStatus.UpdateAvailable)
            {
                UpdatesAvailableDot.Visibility = WpfVisibility.Visible;
                UpdatesNavRadio.ToolTip = $"Update available: {FormatVersionTag(result.LatestVersion)}";
            }
        });

    public void AllowRealClose() => _allowRealClose = true;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBarHelper.Apply(this);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        UpdateMaximizedChromeState();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SettingsViewControl.StopLivePreview();

        if (!_allowRealClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        UpdatesViewControl.CancelActiveOperationIfNotInstalling();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _sessionController.SettingsChanged -= OnSessionSettingsChanged;
        HistoryViewControl.EntryCountChanged -= OnHistoryEntryCountChanged;
        UpdatesViewControl.UpdateAvailableDetected -= OnUpdateAvailableDetected;

        SettingsViewControl.StopLivePreview();
        SettingsViewControl.CancelActiveTests();
        HistoryViewControl.Detach();
        LogsViewControl.Detach();
        UpdatesViewControl.Detach();
        base.OnClosed(e);
    }

    private void ShowSettingsRoutingTab()
    {
        _sessionController.DismissActiveOverlay();
        SettingsViewControl.ShowAiRoutingTab();
        SettingsNavRadio.IsChecked = true;
        DisplayActiveView();
    }

    private void ShowSettingsSystemTab()
    {
        _sessionController.DismissActiveOverlay();
        SettingsViewControl.ShowSystemTab();
        SettingsNavRadio.IsChecked = true;
        DisplayActiveView();
    }

    private void OnNavigationChecked(object sender, WpfRoutedEventArgs e) =>
        DisplayActiveView();

    private void DisplayActiveView()
    {
        if (HistoryViewControl is null
            || LogsViewControl is null
            || SettingsViewControl is null
            || UpdatesViewControl is null)
        {
            return;
        }

        bool isSettings = SettingsNavRadio.IsChecked == true;
        if (!isSettings)
        {
            SettingsViewControl.StopLivePreview();
        }

        HistoryViewControl.Visibility = HistoryNavRadio.IsChecked == true
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
        LogsViewControl.Visibility = LogsNavRadio.IsChecked == true
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
        SettingsViewControl.Visibility = isSettings
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
        UpdatesViewControl.Visibility = UpdatesNavRadio.IsChecked == true
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
    }

    private void OnMinimizeButtonClicked(object sender, WpfRoutedEventArgs e) =>
        WindowState = WpfWindowState.Minimized;

    private void OnMaximizeRestoreButtonClicked(object sender, WpfRoutedEventArgs e) =>
        WindowState = WindowState == WpfWindowState.Maximized
            ? WpfWindowState.Normal
            : WpfWindowState.Maximized;

    private void OnCloseButtonClicked(object sender, WpfRoutedEventArgs e) =>
        Close();

    private void UpdateMaximizedChromeState()
    {
        bool isMaximized = WindowState == WpfWindowState.Maximized;
        RootLayoutGrid.Margin = isMaximized
            ? new WpfThickness(MaximizedFrameInset)
            : new WpfThickness(0);
        MaximizeGlyphPath.Data = isMaximized
            ? RestoreGlyphGeometry
            : MaximizeGlyphGeometry;
        MaximizeButton.ToolTip = isMaximized ? "Restore Down" : "Maximize";
    }

    private void OnCaptureClicked(object sender, WpfRoutedEventArgs e) =>
        _sessionController.TriggerCapture();

    private void OnPromptModeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingMode || PromptModeComboBox.SelectedItem is not PromptModeOption option)
        {
            return;
        }

        if (_sessionController.CurrentSettings.PromptMode == option.Mode)
        {
            return;
        }

        _sessionController.SetPromptMode(option.Mode);
    }

    private void OnModelStatusClicked(object sender, WpfRoutedEventArgs e) =>
        ShowSettingsRoutingTab();

    private void OnHistoryEntryCountChanged(object? sender, int totalCount) =>
        MarshalToUi(() =>
            NavHistoryCountText.Text = $"{totalCount}/{IPromptHistoryStore.MaxEntries}");

    private void OnUpdateAvailableDetected(object? sender, string latestVersion) =>
        HighlightAvailableUpdate(latestVersion);

    private void OnSessionSettingsChanged(object? sender, AppSettings settings) =>
        MarshalToUi(() =>
        {
            RefreshRailStatus(settings);
            SettingsViewControl.SyncPromptMode(settings.PromptMode);
        });

    private void HandleSettingsSavedFromView(AppSettings updatedSettings)
    {
        _onSettingsSaved(updatedSettings);
        RefreshRailStatus(updatedSettings);
    }

    private void RefreshRailStatus(AppSettings settings)
    {
        CaptureHotkeyLabel.Text = HotkeyKeyCatalog.FormatBinding(settings.CaptureHotkey);

        _isSyncingMode = true;
        try
        {
            PromptModeComboBox.SelectedItem = PromptModeOption.FindOrDefault(settings.PromptMode);
        }
        finally
        {
            _isSyncingMode = false;
        }

        if (ModelStatusButton.Template?.FindName("RailMainModelText", ModelStatusButton) is TextBlock mainText)
        {
            mainText.Text = settings.ResolvePrimaryModelName();
        }

        if (ModelStatusButton.Template?.FindName("RailFallbackModelText", ModelStatusButton) is TextBlock fallbackText
            && ModelStatusButton.Template?.FindName("RailFallbackDot", ModelStatusButton) is Ellipse fallbackDot)
        {
            if (settings.EnableFallback)
            {
                fallbackText.Text = $"Fallback: {settings.ResolveFallbackModelName()}";
                fallbackText.Foreground = FallbackActiveTextBrush;
                fallbackDot.Fill = FallbackActiveDotBrush;
            }
            else
            {
                fallbackText.Text = "Fallback off";
                fallbackText.Foreground = FallbackInactiveTextBrush;
                fallbackDot.Fill = FallbackInactiveDotBrush;
            }
        }
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded,
            () => RefreshRailStatus(_sessionController.CurrentSettings));
    }

    private static string FormatVersionTag(string? version)
    {
        string trimmed = (version ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return "v1.1.0";
        }

        return trimmed.StartsWith('v') || trimmed.StartsWith('V') ? trimmed : $"v{trimmed}";
    }

    private void MarshalToUi(Action action)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            action();
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
    }

    private static WpfSolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new WpfSolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static WpfGeometry CreateFrozenGeometry(string pathData)
    {
        var geometry = WpfGeometry.Parse(pathData);
        geometry.Freeze();
        return geometry;
    }
}
