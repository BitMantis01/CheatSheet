using System.IO;
using System.Reflection;
using System.Windows.Threading;
using CheatSheet.App.Platform;
using CheatSheet.App.Storage;
using CheatSheet.App.UI;
using CheatSheet.Core.Clients;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using WpfApplication = System.Windows.Application;
using WpfExitEventArgs = System.Windows.ExitEventArgs;
using WpfMessageBox = System.Windows.MessageBox;
using WpfMessageBoxButton = System.Windows.MessageBoxButton;
using WpfMessageBoxImage = System.Windows.MessageBoxImage;
using WpfStartupEventArgs = System.Windows.StartupEventArgs;
using WpfWindow = System.Windows.Window;
using WpfWindowState = System.Windows.WindowState;

namespace CheatSheet.App;

public partial class App : WpfApplication
{
    private const string SingleInstanceMutexName = "CheatSheet_SingleInstance_Mutex";
    private const string DefaultAppVersion = "1.0.0";
    private static readonly TimeSpan BackgroundUpdateCheckDelay = TimeSpan.FromSeconds(5);

    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private string _currentVersion = DefaultAppVersion;
    private FileAppLogger? _logger;
    private JsonPromptHistoryStore? _historyStore;
    private Win32HotkeyManager? _hotkeyManager;
    private GeminiVisionClient? _geminiVisionClient;
    private DeepSeekVisionClient? _deepSeekVisionClient;
    private OverlayPresenter? _overlayPresenter;
    private ISecretProtector? _secretProtector;
    private IStartupRegistrationService? _startupRegistrationService;
    private GitHubUpdateService? _updateService;
    private IUpdateInstaller? _updateInstaller;
    private SessionController? _sessionController;
    private MainWindow? _mainWindow;
    private TrayIconHost? _trayIconHost;
    private SettingsWindow? _settingsWindow;
    private UpdateDialog? _updateDialog;
    private UpdateCheckResult? _latestBackgroundUpdateResult;
    private CancellationTokenSource? _backgroundUpdateCts;

    protected override void OnStartup(WpfStartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;

        try
        {
            if (!TryAcquireSingleInstanceLock())
            {
                WpfMessageBox.Show(
                    "CheatSheet is already running in the system tray.",
                    "CheatSheet",
                    WpfMessageBoxButton.OK,
                    WpfMessageBoxImage.Information);
                Shutdown();
                return;
            }

            bool startMinimized = StartupArgumentParser.ShouldStartMinimized(e.Args);
            ComposeApplication();

            if (!startMinimized)
            {
                ShowDashboardWindow();
                OpenSettingsIfApiKeyMissing();
            }
            else
            {
                _logger?.LogInfo("Startup", "Started minimized in the system tray.");
            }

            StartBackgroundUpdateCheckIfConfigured();
        }
        catch (Exception ex)
        {
            ReportUnhandledError("Startup failed", ex);
            DisposeApplicationResources();
            ReleaseSingleInstanceLock();
            Shutdown(1);
        }
    }

    protected override void OnExit(WpfExitEventArgs e)
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;

        DisposeApplicationResources();
        ReleaseSingleInstanceLock();
        base.OnExit(e);
    }

    private bool TryAcquireSingleInstanceLock()
    {
        _singleInstanceMutex = new Mutex(
            initiallyOwned: true,
            name: SingleInstanceMutexName,
            createdNew: out bool createdNew);
        _ownsSingleInstanceMutex = createdNew;
        return createdNew;
    }

    private void ComposeApplication()
    {
        _currentVersion = ResolveCurrentVersion();
        _logger = new FileAppLogger();
        _historyStore = new JsonPromptHistoryStore();
        ISettingsStore settingsStore = new JsonSettingsStore();
        _secretProtector = new DpapiSecretProtector();
        _startupRegistrationService = new WindowsRegistryStartupService();
        _updateService = new GitHubUpdateService(_currentVersion, _secretProtector, _logger);
        _updateInstaller = new WindowsUpdateInstaller(
            () => Dispatcher.BeginInvoke(() => Shutdown()),
            _logger);
        _hotkeyManager = new Win32HotkeyManager(Dispatcher);
        IScreenCapturer screenCapturer = new DpiScreenCapturer();
        _geminiVisionClient = new GeminiVisionClient();
        _deepSeekVisionClient = new DeepSeekVisionClient();
        IAiVisionClient aiVisionClient = new FallbackAiVisionClient(
            _geminiVisionClient,
            _deepSeekVisionClient,
            _secretProtector,
            _logger);
        _overlayPresenter = new OverlayPresenter(Dispatcher);

        _sessionController = new SessionController(
            _hotkeyManager,
            _overlayPresenter,
            screenCapturer,
            aiVisionClient,
            settingsStore,
            _secretProtector,
            _historyStore,
            _logger);

        _sessionController.Start();

        _mainWindow = new MainWindow(
            _sessionController,
            _historyStore,
            _logger,
            _logger.LogDirectoryPath,
            OpenSettingsWindow,
            _currentVersion);
        _mainWindow.CheckForUpdatesRequested += OnCheckForUpdatesRequested;

        _trayIconHost = new TrayIconHost(_sessionController.CurrentSettings.CaptureHotkey);
        _trayIconHost.DashboardRequested += OnTrayDashboardRequested;
        _trayIconHost.CaptureClicked += OnTrayCaptureClicked;
        _trayIconHost.SettingsClicked += OnTraySettingsClicked;
        _trayIconHost.CheckForUpdatesRequested += OnCheckForUpdatesRequested;
        _trayIconHost.ExitClicked += OnTrayExitClicked;
    }

    private void ShowDashboardWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        BringWindowToFront(_mainWindow);
    }

    private void OpenSettingsIfApiKeyMissing()
    {
        if (_sessionController is null || _secretProtector is null)
        {
            return;
        }

        AppSettings settings = _sessionController.CurrentSettings;
        string primaryApiKey = _secretProtector.Unprotect(settings.GetEncryptedApiKey(settings.PrimaryProvider));
        bool hasPrimaryKey = !string.IsNullOrWhiteSpace(primaryApiKey);
        bool hasEnabledFallbackKey = settings.EnableFallback
            && !string.IsNullOrWhiteSpace(_secretProtector.Unprotect(settings.GetEncryptedApiKey(settings.FallbackProvider)));

        if (!hasPrimaryKey && !hasEnabledFallbackKey)
        {
            OpenSettingsWindow();
        }
    }

    private void OnTrayDashboardRequested(object? sender, EventArgs e) =>
        ShowDashboardWindow();

    private void OnTrayCaptureClicked(object? sender, EventArgs e) =>
        _sessionController?.TriggerCapture();

    private void OnTraySettingsClicked(object? sender, EventArgs e) =>
        OpenSettingsWindow();

    private void OnCheckForUpdatesRequested(object? sender, EventArgs e) =>
        OpenUpdateDialog();

    private void OnTrayExitClicked(object? sender, EventArgs e) =>
        Shutdown();

    private void OpenSettingsWindow()
    {
        if (_sessionController is null
            || _secretProtector is null
            || _overlayPresenter is null
            || _startupRegistrationService is null)
        {
            return;
        }

        if (_settingsWindow is not null)
        {
            BringWindowToFront(_settingsWindow);
            return;
        }

        _sessionController.DismissActiveOverlay();

        _settingsWindow = new SettingsWindow(
            _sessionController.CurrentSettings,
            _secretProtector,
            _overlayPresenter,
            _startupRegistrationService,
            HandleSettingsSaved,
            _logger,
            _currentVersion,
            () => OpenUpdateDialog());

        _settingsWindow.Closed += OnSettingsWindowClosed;
        _settingsWindow.Show();
        BringWindowToFront(_settingsWindow);
    }

    private void OpenUpdateDialog(UpdateCheckResult? initialResult = null)
    {
        if (_sessionController is null
            || _updateService is null
            || _updateInstaller is null
            || _logger is null)
        {
            return;
        }

        if (_updateDialog is not null)
        {
            BringWindowToFront(_updateDialog);
            return;
        }

        UpdateCheckResult? effectiveInitialResult = initialResult
            ?? (_latestBackgroundUpdateResult is { Status: UpdateCheckStatus.UpdateAvailable }
                ? _latestBackgroundUpdateResult
                : null);

        _updateDialog = new UpdateDialog(
            _updateService,
            _updateInstaller,
            () => _sessionController.CurrentSettings,
            OpenSettingsWindow,
            _logger,
            effectiveInitialResult);

        _updateDialog.Closed += OnUpdateDialogClosed;
        _updateDialog.Show();
        BringWindowToFront(_updateDialog);
    }

    private void StartBackgroundUpdateCheckIfConfigured()
    {
        if (_sessionController is null || _secretProtector is null || _updateService is null)
        {
            return;
        }

        AppSettings settings = _sessionController.CurrentSettings;
        string gitHubToken = _secretProtector.Unprotect(settings.EncryptedGitHubToken);
        if (string.IsNullOrWhiteSpace(gitHubToken))
        {
            return;
        }

        _backgroundUpdateCts = new CancellationTokenSource();
        CancellationToken token = _backgroundUpdateCts.Token;
        _ = RunBackgroundUpdateCheckAsync(token);
    }

    private async Task RunBackgroundUpdateCheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(BackgroundUpdateCheckDelay, cancellationToken).ConfigureAwait(false);

            SessionController? sessionController = _sessionController;
            GitHubUpdateService? updateService = _updateService;
            if (sessionController is null || updateService is null)
            {
                return;
            }

            UpdateCheckResult result = await updateService
                .CheckForUpdatesAsync(sessionController.CurrentSettings, cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == UpdateCheckStatus.UpdateAvailable)
            {
                _latestBackgroundUpdateResult = result;
                _logger?.LogInfo("Updater", $"Update available: v{result.LatestVersion} (current v{_currentVersion}).");
                _mainWindow?.HighlightAvailableUpdate(result.LatestVersion);
            }
        }
        catch (OperationCanceledException)
        {
            // App shutting down before background update check completed.
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("Updater", $"Background update check failed: {ex.Message}");
        }
    }

    private static string ResolveCurrentVersion()
    {
        string? infoVersion = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(infoVersion))
        {
            return DefaultAppVersion;
        }

        int plusIndex = infoVersion.IndexOf('+');
        string trimmed = (plusIndex >= 0 ? infoVersion[..plusIndex] : infoVersion).Trim();
        return string.IsNullOrEmpty(trimmed) ? DefaultAppVersion : trimmed;
    }

    private static void BringWindowToFront(WpfWindow window)
    {
        if (window.WindowState == WpfWindowState.Minimized)
        {
            window.WindowState = WpfWindowState.Normal;
        }

        bool wasTopmost = window.Topmost;
        window.Topmost = true;
        window.Topmost = wasTopmost;
        window.Activate();
        window.Focus();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ReportUnhandledError("Unexpected UI error", e.Exception);
        e.Handled = true;
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Exception exception = e.ExceptionObject as Exception
            ?? new InvalidOperationException($"Unhandled non-exception error: {e.ExceptionObject}");
        _logger?.LogError("Unhandled", $"Unhandled background error: {exception.Message}");
        TryWriteErrorLog(GetErrorLogPath(), "Unhandled background error", exception);
    }

    private void ReportUnhandledError(string context, Exception exception)
    {
        _logger?.LogError("Unhandled", $"{context}: {exception.Message}");
        string errorLogPath = GetErrorLogPath();
        TryWriteErrorLog(errorLogPath, context, exception);

        WpfMessageBox.Show(
            $"CheatSheet encountered an error ({context}):\n\n{exception.Message}\n\nDetails were logged to:\n{errorLogPath}",
            "CheatSheet Error",
            WpfMessageBoxButton.OK,
            WpfMessageBoxImage.Error);
    }

    private static void TryWriteErrorLog(string errorLogPath, string context, Exception exception)
    {
        try
        {
            string? directory = Path.GetDirectoryName(errorLogPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string entry = $"[{DateTimeOffset.Now:O}] {context}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(errorLogPath, entry);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (ArgumentException)
        {
        }
    }

    private static string GetErrorLogPath()
    {
        string appDataDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appDataDirectory, "CheatSheet", "error.log");
    }

    private void HandleSettingsSaved(AppSettings updatedSettings)
    {
        _sessionController?.ApplyAndSaveSettings(updatedSettings);
        _trayIconHost?.UpdateCaptureHotkeyLabel(updatedSettings.CaptureHotkey);
    }

    private void OnSettingsWindowClosed(object? sender, EventArgs e)
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Closed -= OnSettingsWindowClosed;
            _settingsWindow = null;
        }
    }

    private void OnUpdateDialogClosed(object? sender, EventArgs e)
    {
        if (_updateDialog is not null)
        {
            _updateDialog.Closed -= OnUpdateDialogClosed;
            _updateDialog = null;
        }
    }

    private void DisposeApplicationResources()
    {
        if (_backgroundUpdateCts is not null)
        {
            try
            {
                _backgroundUpdateCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            _backgroundUpdateCts.Dispose();
            _backgroundUpdateCts = null;
        }

        if (_updateDialog is not null)
        {
            _updateDialog.Closed -= OnUpdateDialogClosed;
            _updateDialog.Close();
            _updateDialog = null;
        }

        if (_settingsWindow is not null)
        {
            _settingsWindow.Closed -= OnSettingsWindowClosed;
            _settingsWindow.Close();
            _settingsWindow = null;
        }

        if (_mainWindow is not null)
        {
            _mainWindow.CheckForUpdatesRequested -= OnCheckForUpdatesRequested;
            _mainWindow.AllowRealClose();
            _mainWindow.Close();
            _mainWindow = null;
        }

        if (_trayIconHost is not null)
        {
            _trayIconHost.DashboardRequested -= OnTrayDashboardRequested;
            _trayIconHost.CaptureClicked -= OnTrayCaptureClicked;
            _trayIconHost.SettingsClicked -= OnTraySettingsClicked;
            _trayIconHost.CheckForUpdatesRequested -= OnCheckForUpdatesRequested;
            _trayIconHost.ExitClicked -= OnTrayExitClicked;
            _trayIconHost.Dispose();
            _trayIconHost = null;
        }

        _updateService?.Dispose();
        _updateService = null;
        _updateInstaller = null;

        _sessionController?.Dispose();
        _sessionController = null;

        _overlayPresenter?.Dispose();
        _overlayPresenter = null;

        _geminiVisionClient?.Dispose();
        _geminiVisionClient = null;

        _deepSeekVisionClient?.Dispose();
        _deepSeekVisionClient = null;

        _hotkeyManager?.Dispose();
        _hotkeyManager = null;

        _startupRegistrationService = null;
    }

    private void ReleaseSingleInstanceLock()
    {
        if (_singleInstanceMutex is null)
        {
            return;
        }

        if (_ownsSingleInstanceMutex)
        {
            _singleInstanceMutex.ReleaseMutex();
            _ownsSingleInstanceMutex = false;
        }

        _singleInstanceMutex.Dispose();
        _singleInstanceMutex = null;
    }
}
