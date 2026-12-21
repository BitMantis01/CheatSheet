using System.Diagnostics;
using CheatSheet.App.Platform;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using WpfRoutedEventArgs = System.Windows.RoutedEventArgs;
using WpfUserControl = System.Windows.Controls.UserControl;
using WpfVisibility = System.Windows.Visibility;

namespace CheatSheet.App.UI.Views;

public partial class UpdatesView : WpfUserControl
{
    private const string LogCategory = "Updater";
    private const double BytesPerMegabyte = 1024.0 * 1024.0;

    private IAppUpdateService? _updateService;
    private IUpdateInstaller? _updateInstaller;
    private Func<AppSettings>? _getCurrentSettings;
    private Action? _openSystemSettingsAction;
    private IAppLogger? _logger;

    private UpdateCheckResult? _currentResult;
    private CancellationTokenSource? _activeOperationCts;
    private bool _isLaunchingInstaller;
    private bool _isOperationRunning;

    public UpdatesView()
    {
        InitializeComponent();
    }

    public event EventHandler<string>? UpdateAvailableDetected;

    public void Initialize(
        IAppUpdateService updateService,
        IUpdateInstaller updateInstaller,
        Func<AppSettings> getCurrentSettings,
        Action openSystemSettingsAction,
        IAppLogger logger)
    {
        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
        _updateInstaller = updateInstaller ?? throw new ArgumentNullException(nameof(updateInstaller));
        _getCurrentSettings = getCurrentSettings ?? throw new ArgumentNullException(nameof(getCurrentSettings));
        _openSystemSettingsAction = openSystemSettingsAction ?? throw new ArgumentNullException(nameof(openSystemSettingsAction));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        InstalledVersionText.Text = $"Installed {FormatVersionLabel(_updateService.CurrentVersion)}";
        IdleRepoText.Text = $"Check GitHub Releases for {ResolveRepositoryLabel(_getCurrentSettings().UpdateRepository)}.";
    }

    public void ApplyCachedResult(UpdateCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (_isOperationRunning || _isLaunchingInstaller)
        {
            return;
        }

        ApplyCheckResult(result);
    }

    public bool HasResult => _currentResult is not null;

    public bool IsBusy => _isOperationRunning || _isLaunchingInstaller;

    public void StartCheckIfIdle()
    {
        if (IsBusy)
        {
            return;
        }

        _ = CheckForUpdatesAsync();
    }

    public async Task CheckForUpdatesAsync()
    {
        if (_updateService is null || _getCurrentSettings is null)
        {
            return;
        }

        AppSettings settings = _getCurrentSettings();
        string repositoryLabel = ResolveRepositoryLabel(settings.UpdateRepository);
        CancellationToken token = BeginNewOperation();
        _isOperationRunning = true;
        CheckForUpdatesButton.IsEnabled = false;
        ShowCheckingState(repositoryLabel);

        try
        {
            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync(settings, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            ApplyCheckResult(result);
        }
        catch (OperationCanceledException)
        {
            if (_currentResult is not null)
            {
                ApplyCheckResult(_currentResult);
            }
            else
            {
                ShowIdleState();
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(LogCategory, $"Unexpected error checking for updates: {ex.Message}");
            ShowErrorState("Update check failed", "Unexpected error", ex.Message, showSettingsAction: false);
        }
        finally
        {
            _isOperationRunning = false;
            CheckForUpdatesButton.IsEnabled = true;
            DisposeOperationIfMatching(token);
        }
    }

    public void CancelActiveOperationIfNotInstalling()
    {
        if (!_isLaunchingInstaller)
        {
            CancelActiveOperation();
        }
    }

    public void Detach()
    {
        if (!_isLaunchingInstaller)
        {
            CancelAndDisposeActiveOperation();
        }
    }

    private void ApplyCheckResult(UpdateCheckResult result)
    {
        _currentResult = result;

        switch (result.Status)
        {
            case UpdateCheckStatus.UpToDate:
                ShowUpToDateState(result);
                break;

            case UpdateCheckStatus.UpdateAvailable:
                ShowAvailableState(result);
                UpdateAvailableDetected?.Invoke(this, result.LatestVersion);
                break;

            case UpdateCheckStatus.AuthenticationRequired:
                ShowAuthRequiredState(result);
                break;

            case UpdateCheckStatus.NotConfigured:
                ShowErrorState(
                    "Not configured",
                    "Update repository is not set",
                    result.ErrorMessage,
                    showSettingsAction: true);
                break;

            case UpdateCheckStatus.RateLimited:
                ShowErrorState(
                    "Rate limited",
                    "GitHub API rate limit reached",
                    result.ErrorMessage,
                    showSettingsAction: true);
                break;

            case UpdateCheckStatus.NetworkError:
                ShowErrorState(
                    "Network error",
                    "Could not reach GitHub",
                    result.ErrorMessage,
                    showSettingsAction: false);
                break;

            default:
                ShowErrorState(
                    "Update check failed",
                    "Could not check for updates",
                    string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? "GitHub returned an unexpected response."
                        : result.ErrorMessage,
                    showSettingsAction: false);
                break;
        }
    }

    private async Task StartDownloadAndInstallAsync(UpdateCheckResult update)
    {
        if (_updateService is null || _updateInstaller is null || _getCurrentSettings is null)
        {
            return;
        }

        string? targetExecutablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(targetExecutablePath))
        {
            ShowErrorState(
                "Install failed",
                "Could not locate current executable",
                "Unable to determine the running CheatSheet executable path.",
                showSettingsAction: false);
            return;
        }

        AppSettings settings = _getCurrentSettings();
        string updatesDirectory = WindowsUpdateInstaller.GetDefaultUpdatesDirectory();
        CancellationToken token = BeginNewOperation();
        _isOperationRunning = true;
        CheckForUpdatesButton.IsEnabled = false;

        ShowProgressState(
            title: $"Downloading {FormatVersionLabel(update.LatestVersion)}…",
            subtitle: $"Downloading {update.AssetName}…",
            bytesText: FormatByteProgress(0, update.AssetSizeBytes > 0 ? update.AssetSizeBytes : null),
            percentage: 0.0,
            isIndeterminate: update.AssetSizeBytes <= 0);

        var progress = new Progress<UpdateDownloadProgress>(OnDownloadProgressReported);

        try
        {
            string downloadedPath = await _updateService.DownloadUpdateAsync(
                update,
                settings,
                updatesDirectory,
                progress,
                token);

            _isLaunchingInstaller = true;
            ShowRestartingState();

            _updateInstaller.LaunchSwapAndRestart(
                downloadedPath,
                targetExecutablePath,
                Environment.ProcessId);
        }
        catch (OperationCanceledException)
        {
            _isLaunchingInstaller = false;
            if (_currentResult is { Status: UpdateCheckStatus.UpdateAvailable })
            {
                ShowAvailableState(_currentResult);
            }
        }
        catch (Exception ex)
        {
            _isLaunchingInstaller = false;
            _logger?.LogError(LogCategory, $"Update download or install failed: {ex.Message}");
            ShowErrorState(
                "Install failed",
                "Could not install update",
                ex.Message,
                showSettingsAction: false);
        }
        finally
        {
            _isOperationRunning = false;
            if (!_isLaunchingInstaller)
            {
                CheckForUpdatesButton.IsEnabled = true;
            }

            DisposeOperationIfMatching(token);
        }
    }

    private void OnDownloadProgressReported(UpdateDownloadProgress progress)
    {
        if (_isLaunchingInstaller)
        {
            return;
        }

        bool isVerifying = progress.StatusMessage.Contains("Verifying", StringComparison.OrdinalIgnoreCase);
        ProgressTitleText.Text = isVerifying ? "Verifying checksum…" : "Downloading update…";
        ProgressSubtitleText.Text = progress.StatusMessage;
        ProgressBytesText.Text = FormatByteProgress(progress.BytesReceived, progress.TotalBytes);

        if (isVerifying || progress.Percentage is null)
        {
            DownloadProgressBar.IsIndeterminate = true;
            ProgressPercentText.Text = isVerifying ? "SHA-256" : "…";
        }
        else
        {
            double clamped = Math.Clamp(progress.Percentage.Value, 0.0, 100.0);
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = clamped;
            ProgressPercentText.Text = $"{clamped:0}%";
        }
    }

    private void ShowIdleState()
    {
        SetActivePanel(IdlePanel);
        HideChangelog();
    }

    private void ShowCheckingState(string repositoryLabel)
    {
        CheckingRepoText.Text = $"Contacting {repositoryLabel}…";
        SetActivePanel(CheckingPanel);
        HideChangelog();
    }

    private void ShowUpToDateState(UpdateCheckResult result)
    {
        string currentLabel = FormatVersionLabel(result.CurrentVersion);
        UpToDateTitleText.Text = "You're up to date";
        UpToDateDetailText.Text = string.IsNullOrWhiteSpace(result.LatestVersion)
            ? $"CheatSheet {currentLabel} is the latest published release."
            : $"CheatSheet {currentLabel} matches the latest release ({FormatVersionLabel(result.LatestVersion)}).";

        UpToDateGitHubButton.Visibility = HasValidWebUrl(result.ReleasePageUrl)
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;

        SetActivePanel(UpToDatePanel);

        if (!string.IsNullOrWhiteSpace(result.ReleaseNotes))
        {
            string versionLabel = !string.IsNullOrWhiteSpace(result.LatestVersion)
                ? FormatVersionLabel(result.LatestVersion)
                : currentLabel;
            ShowChangelog($"Release Notes — {versionLabel}", result.ReleaseNotes);
        }
        else
        {
            HideChangelog();
        }
    }

    private void ShowAvailableState(UpdateCheckResult result)
    {
        string latestLabel = FormatVersionLabel(result.LatestVersion);
        VersionTransitionText.Text =
            $"{FormatVersionLabel(result.CurrentVersion)} → {latestLabel}";

        string assetName = string.IsNullOrWhiteSpace(result.AssetName) ? "CheatSheet.exe" : result.AssetName;
        string sizeLabel = result.AssetSizeBytes > 0 ? FormatMegabytes(result.AssetSizeBytes) : "size unknown";
        AssetInfoText.Text = $"{assetName} · {sizeLabel}";

        AvailableGitHubButton.Visibility = HasValidWebUrl(result.ReleasePageUrl)
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;

        SetActivePanel(AvailablePanel);
        ShowChangelog($"Release Notes — {latestLabel}", result.ReleaseNotes);
    }

    private void ShowAuthRequiredState(UpdateCheckResult result)
    {
        string repoLabel = ResolveRepositoryLabel(_getCurrentSettings?.Invoke().UpdateRepository);
        AuthGuidanceText.Text =
            $"Public repositories with published releases do not need a token. For private repositories or forks ({repoLabel}), add a fine-grained GitHub token with Contents (Read-only) access in Settings → Shortcuts & System — or clear an expired token.";
        AuthDetailText.Text = result.ErrorMessage;
        AuthDetailText.Visibility = string.IsNullOrWhiteSpace(result.ErrorMessage)
            ? WpfVisibility.Collapsed
            : WpfVisibility.Visible;

        SetActivePanel(AuthRequiredPanel);
        HideChangelog();
    }

    private void ShowErrorState(
        string badgeText,
        string titleText,
        string messageText,
        bool showSettingsAction)
    {
        ErrorBadgeText.Text = badgeText;
        ErrorTitleText.Text = titleText;
        ErrorMessageText.Text = messageText;
        ErrorSettingsButton.Visibility = showSettingsAction ? WpfVisibility.Visible : WpfVisibility.Collapsed;

        SetActivePanel(ErrorPanel);
        HideChangelog();
    }

    private void ShowProgressState(
        string title,
        string subtitle,
        string bytesText,
        double percentage,
        bool isIndeterminate)
    {
        ProgressTitleText.Text = title;
        ProgressSubtitleText.Text = subtitle;
        ProgressBytesText.Text = bytesText;
        DownloadProgressBar.IsIndeterminate = isIndeterminate;
        DownloadProgressBar.Value = percentage;
        ProgressPercentText.Text = isIndeterminate ? "…" : $"{percentage:0}%";
        CancelDownloadButton.IsEnabled = true;

        SetActivePanel(ProgressPanel);
    }

    private void ShowRestartingState()
    {
        ProgressTitleText.Text = "Restarting…";
        ProgressSubtitleText.Text = "Applying verified update and relaunching CheatSheet…";
        DownloadProgressBar.IsIndeterminate = true;
        ProgressPercentText.Text = "100%";
        CancelDownloadButton.IsEnabled = false;

        SetActivePanel(ProgressPanel);
    }

    private void ShowChangelog(string heading, string? markdown)
    {
        ChangelogHeadingText.Text = heading;
        ChangelogHost.Content = ReleaseNotesRenderer.Render(
            markdown,
            errorMessage => _logger?.LogWarning(LogCategory, $"Could not open release note link: {errorMessage}"));
        ChangelogSection.Visibility = WpfVisibility.Visible;
    }

    private void HideChangelog()
    {
        ChangelogHost.Content = null;
        ChangelogSection.Visibility = WpfVisibility.Collapsed;
    }

    private void SetActivePanel(System.Windows.FrameworkElement activePanel)
    {
        IdlePanel.Visibility = ReferenceEquals(activePanel, IdlePanel) ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        CheckingPanel.Visibility = ReferenceEquals(activePanel, CheckingPanel) ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        UpToDatePanel.Visibility = ReferenceEquals(activePanel, UpToDatePanel) ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        AvailablePanel.Visibility = ReferenceEquals(activePanel, AvailablePanel) ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        ProgressPanel.Visibility = ReferenceEquals(activePanel, ProgressPanel) ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        AuthRequiredPanel.Visibility = ReferenceEquals(activePanel, AuthRequiredPanel) ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        ErrorPanel.Visibility = ReferenceEquals(activePanel, ErrorPanel) ? WpfVisibility.Visible : WpfVisibility.Collapsed;
    }

    private void OnCheckForUpdatesClicked(object sender, WpfRoutedEventArgs e) =>
        StartCheckIfIdle();

    private async void OnDownloadInstallClicked(object sender, WpfRoutedEventArgs e)
    {
        if (_currentResult is { Status: UpdateCheckStatus.UpdateAvailable })
        {
            await StartDownloadAndInstallAsync(_currentResult);
        }
    }

    private void OnCancelClicked(object sender, WpfRoutedEventArgs e) =>
        CancelActiveOperation();

    private void OnOpenSystemSettingsClicked(object sender, WpfRoutedEventArgs e) =>
        _openSystemSettingsAction?.Invoke();

    private void OnOpenGitHubClicked(object sender, WpfRoutedEventArgs e)
    {
        string? url = _currentResult?.ReleasePageUrl;
        if (!HasValidWebUrl(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(LogCategory, $"Could not open GitHub release page: {ex.Message}");
        }
    }

    private CancellationToken BeginNewOperation()
    {
        CancelAndDisposeActiveOperation();
        _activeOperationCts = new CancellationTokenSource();
        return _activeOperationCts.Token;
    }

    private void CancelActiveOperation()
    {
        try
        {
            _activeOperationCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void DisposeOperationIfMatching(CancellationToken token)
    {
        if (_activeOperationCts is not null && _activeOperationCts.Token == token)
        {
            _activeOperationCts.Dispose();
            _activeOperationCts = null;
        }
    }

    private void CancelAndDisposeActiveOperation()
    {
        if (_activeOperationCts is null)
        {
            return;
        }

        try
        {
            _activeOperationCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _activeOperationCts.Dispose();
        _activeOperationCts = null;
    }

    private static bool HasValidWebUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
        && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase));

    private static string ResolveRepositoryLabel(string? repository) =>
        string.IsNullOrWhiteSpace(repository)
            ? AppSettings.DefaultUpdateRepository
            : repository.Trim();

    private static string FormatVersionLabel(string? version)
    {
        string trimmed = (version ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return "v0.0.0";
        }

        return trimmed.StartsWith('v') || trimmed.StartsWith('V') ? trimmed : $"v{trimmed}";
    }

    private static string FormatMegabytes(long bytes) =>
        $"{bytes / BytesPerMegabyte:0.0} MB";

    private static string FormatByteProgress(long bytesReceived, long? totalBytes) =>
        totalBytes is > 0
            ? $"{FormatMegabytes(bytesReceived)} / {FormatMegabytes(totalBytes.Value)}"
            : FormatMegabytes(bytesReceived);
}
