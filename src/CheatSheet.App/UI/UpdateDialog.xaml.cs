using System.ComponentModel;
using System.Diagnostics;
using CheatSheet.App.Platform;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using WpfRoutedEventArgs = System.Windows.RoutedEventArgs;
using WpfVisibility = System.Windows.Visibility;
using WpfWindow = System.Windows.Window;

namespace CheatSheet.App.UI;

public partial class UpdateDialog : WpfWindow
{
    private const string LogCategory = "Updater";
    private const double BytesPerMegabyte = 1024.0 * 1024.0;

    private readonly IAppUpdateService _updateService;
    private readonly IUpdateInstaller _updateInstaller;
    private readonly Func<AppSettings> _getCurrentSettings;
    private readonly Action _openSettingsAction;
    private readonly IAppLogger _logger;
    private readonly UpdateCheckResult? _initialResult;

    // Must start true so XAML events during InitializeComponent() never touch uninitialized controls.
    private bool _isInitializing = true;
    private UpdateDialogState _state = UpdateDialogState.Checking;
    private UpdateCheckResult? _currentResult;
    private CancellationTokenSource? _activeOperationCts;
    private bool _isLaunchingInstaller;

    public UpdateDialog(
        IAppUpdateService updateService,
        IUpdateInstaller updateInstaller,
        Func<AppSettings> getCurrentSettings,
        Action openSettingsAction,
        IAppLogger logger,
        UpdateCheckResult? initialResult = null)
    {
        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
        _updateInstaller = updateInstaller ?? throw new ArgumentNullException(nameof(updateInstaller));
        _getCurrentSettings = getCurrentSettings ?? throw new ArgumentNullException(nameof(getCurrentSettings));
        _openSettingsAction = openSettingsAction ?? throw new ArgumentNullException(nameof(openSettingsAction));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _initialResult = initialResult;

        InitializeComponent();

        CurrentVersionBadgeText.Text = FormatVersionLabel(_updateService.CurrentVersion);
        HeaderSubtitleText.Text = ResolveRepositoryLabel(_getCurrentSettings().UpdateRepository);

        _isInitializing = false;
        Loaded += OnDialogLoaded;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isLaunchingInstaller)
        {
            CancelActiveOperation();
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        Loaded -= OnDialogLoaded;
        CancelAndDisposeActiveOperation();
        base.OnClosed(e);
    }

    private async void OnDialogLoaded(object sender, WpfRoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        Loaded -= OnDialogLoaded;

        if (_initialResult is not null)
        {
            ApplyCheckResult(_initialResult);
            return;
        }

        await RunUpdateCheckAsync();
    }

    private async Task RunUpdateCheckAsync()
    {
        AppSettings settings = _getCurrentSettings();
        string repositoryLabel = ResolveRepositoryLabel(settings.UpdateRepository);
        HeaderSubtitleText.Text = repositoryLabel;

        CancellationToken token = BeginNewOperation();
        ShowCheckingState(repositoryLabel);

        try
        {
            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync(settings, token);
            if (!IsLoaded)
            {
                return;
            }

            ApplyCheckResult(result);
        }
        catch (OperationCanceledException)
        {
            // Dialog closed or operation superseded.
        }
        catch (Exception ex)
        {
            _logger.LogError(LogCategory, $"Unexpected error checking for updates: {ex.Message}");
            if (IsLoaded)
            {
                ShowErrorState("Update Check Failed", "Unexpected error", ex.Message, showOpenSettings: false);
            }
        }
        finally
        {
            DisposeOperationIfMatching(token);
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
                break;

            case UpdateCheckStatus.AuthenticationRequired:
                ShowAuthRequiredState(result);
                break;

            case UpdateCheckStatus.NotConfigured:
                ShowErrorState(
                    "Not Configured",
                    "Update repository is not set",
                    result.ErrorMessage,
                    showOpenSettings: true);
                break;

            case UpdateCheckStatus.RateLimited:
                ShowErrorState(
                    "Rate Limited",
                    "GitHub API rate limit reached",
                    result.ErrorMessage,
                    showOpenSettings: true);
                break;

            case UpdateCheckStatus.NetworkError:
                ShowErrorState(
                    "Network Error",
                    "Could not reach GitHub",
                    result.ErrorMessage,
                    showOpenSettings: false);
                break;

            default:
                ShowErrorState(
                    "Update Check Failed",
                    "Could not check for updates",
                    string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? "GitHub returned an unexpected response."
                        : result.ErrorMessage,
                    showOpenSettings: false);
                break;
        }
    }

    private async Task StartDownloadAndInstallAsync(UpdateCheckResult update)
    {
        string? targetExecutablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(targetExecutablePath))
        {
            ShowErrorState(
                "Install Failed",
                "Could not locate current executable",
                "Unable to determine the running CheatSheet executable path.",
                showOpenSettings: false);
            return;
        }

        AppSettings settings = _getCurrentSettings();
        string updatesDirectory = WindowsUpdateInstaller.GetDefaultUpdatesDirectory();
        CancellationToken token = BeginNewOperation();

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
            if (IsLoaded && _currentResult is { Status: UpdateCheckStatus.UpdateAvailable })
            {
                ShowAvailableState(_currentResult);
            }
        }
        catch (Exception ex)
        {
            _isLaunchingInstaller = false;
            _logger.LogError(LogCategory, $"Update download or install failed: {ex.Message}");
            if (IsLoaded)
            {
                ShowErrorState(
                    "Install Failed",
                    "Could not install update",
                    ex.Message,
                    showOpenSettings: false);
            }
        }
        finally
        {
            DisposeOperationIfMatching(token);
        }
    }

    private void OnDownloadProgressReported(UpdateDownloadProgress progress)
    {
        if (!IsLoaded || _isLaunchingInstaller)
        {
            return;
        }

        bool isVerifying = progress.StatusMessage.Contains("Verifying", StringComparison.OrdinalIgnoreCase);
        ProgressTitleText.Text = isVerifying ? "Verifying update…" : "Downloading update…";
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

    private void ShowCheckingState(string repositoryLabel)
    {
        SetActivePanel(UpdateDialogState.Checking);
        CheckingRepoText.Text = $"Contacting {repositoryLabel}…";
        OpenGitHubButton.Visibility = WpfVisibility.Collapsed;
        SecondaryActionButton.Content = "Cancel";
        SecondaryActionButton.IsEnabled = true;
        PrimaryActionButton.Visibility = WpfVisibility.Collapsed;
    }

    private void ShowUpToDateState(UpdateCheckResult result)
    {
        SetActivePanel(UpdateDialogState.UpToDate);
        UpToDateMessageText.Text = $"CheatSheet {FormatVersionLabel(result.CurrentVersion)} is up to date.";
        UpToDateDetailText.Text = string.IsNullOrWhiteSpace(result.LatestVersion)
            ? "You are running the latest published release."
            : $"Latest GitHub release: {FormatVersionLabel(result.LatestVersion)}.";

        OpenGitHubButton.Visibility = HasValidWebUrl(result.ReleasePageUrl)
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
        SecondaryActionButton.Content = "Close";
        SecondaryActionButton.IsEnabled = true;
        PrimaryActionButton.Content = "Check Again";
        PrimaryActionButton.Visibility = WpfVisibility.Visible;
        PrimaryActionButton.IsEnabled = true;
    }

    private void ShowAvailableState(UpdateCheckResult result)
    {
        SetActivePanel(UpdateDialogState.Available);
        VersionTransitionText.Text =
            $"{FormatVersionLabel(result.CurrentVersion)} → {FormatVersionLabel(result.LatestVersion)}";
        ReleaseNameText.Text = string.IsNullOrWhiteSpace(result.ReleaseName)
            ? $"CheatSheet {FormatVersionLabel(result.LatestVersion)}"
            : result.ReleaseName.Trim();
        ReleaseNotesTextBox.Text = string.IsNullOrWhiteSpace(result.ReleaseNotes)
            ? "No release notes provided for this version."
            : result.ReleaseNotes.Trim();
        AssetNameText.Text = string.IsNullOrWhiteSpace(result.AssetName) ? "CheatSheet.exe" : result.AssetName;
        AssetSizeText.Text = result.AssetSizeBytes > 0 ? FormatMegabytes(result.AssetSizeBytes) : "Size unknown";

        OpenGitHubButton.Visibility = HasValidWebUrl(result.ReleasePageUrl)
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
        SecondaryActionButton.Content = "Later";
        SecondaryActionButton.IsEnabled = true;
        PrimaryActionButton.Content = "Download & Install";
        PrimaryActionButton.Visibility = WpfVisibility.Visible;
        PrimaryActionButton.IsEnabled = true;
    }

    private void ShowAuthRequiredState(UpdateCheckResult result)
    {
        SetActivePanel(UpdateDialogState.AuthenticationRequired);
        string repoLabel = ResolveRepositoryLabel(_getCurrentSettings().UpdateRepository);
        AuthGuidanceText.Text =
            $"No GitHub token is needed for public repositories with published releases. For private repositories or forks ({repoLabel}), create a Fine-Grained GitHub Personal Access Token with Contents (Read-only) permission in Settings → Updates — or clear any expired token saved there.";
        AuthDetailText.Text = result.ErrorMessage;

        OpenGitHubButton.Visibility = WpfVisibility.Collapsed;
        SecondaryActionButton.Content = "Close";
        SecondaryActionButton.IsEnabled = true;
        PrimaryActionButton.Content = "Open Settings";
        PrimaryActionButton.Visibility = WpfVisibility.Visible;
        PrimaryActionButton.IsEnabled = true;
    }

    private void ShowErrorState(
        string badgeText,
        string titleText,
        string messageText,
        bool showOpenSettings)
    {
        SetActivePanel(showOpenSettings ? UpdateDialogState.ErrorWithSettings : UpdateDialogState.Error);
        ErrorBadgeText.Text = badgeText;
        ErrorTitleText.Text = titleText;
        ErrorMessageText.Text = messageText;

        OpenGitHubButton.Visibility = WpfVisibility.Collapsed;
        SecondaryActionButton.Content = "Close";
        SecondaryActionButton.IsEnabled = true;
        PrimaryActionButton.Content = showOpenSettings ? "Open Settings" : "Check Again";
        PrimaryActionButton.Visibility = WpfVisibility.Visible;
        PrimaryActionButton.IsEnabled = true;
    }

    private void ShowProgressState(
        string title,
        string subtitle,
        string bytesText,
        double percentage,
        bool isIndeterminate)
    {
        SetActivePanel(UpdateDialogState.Progress);
        ProgressTitleText.Text = title;
        ProgressSubtitleText.Text = subtitle;
        ProgressBytesText.Text = bytesText;
        DownloadProgressBar.IsIndeterminate = isIndeterminate;
        DownloadProgressBar.Value = percentage;
        ProgressPercentText.Text = isIndeterminate ? "…" : $"{percentage:0}%";

        OpenGitHubButton.Visibility = WpfVisibility.Collapsed;
        SecondaryActionButton.Content = "Cancel";
        SecondaryActionButton.IsEnabled = true;
        PrimaryActionButton.Visibility = WpfVisibility.Collapsed;
    }

    private void ShowRestartingState()
    {
        SetActivePanel(UpdateDialogState.Installing);
        ProgressTitleText.Text = "Restarting…";
        ProgressSubtitleText.Text = "Applying verified update and relaunching CheatSheet…";
        DownloadProgressBar.IsIndeterminate = true;
        ProgressPercentText.Text = "100%";

        SecondaryActionButton.Content = "Cancel";
        SecondaryActionButton.IsEnabled = false;
        PrimaryActionButton.Visibility = WpfVisibility.Collapsed;
    }

    private void SetActivePanel(UpdateDialogState state)
    {
        _state = state;
        CheckingPanel.Visibility = state == UpdateDialogState.Checking ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        UpToDatePanel.Visibility = state == UpdateDialogState.UpToDate ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        AvailablePanel.Visibility = state == UpdateDialogState.Available ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        AuthRequiredPanel.Visibility = state == UpdateDialogState.AuthenticationRequired
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
        ErrorPanel.Visibility = state is UpdateDialogState.Error or UpdateDialogState.ErrorWithSettings
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
        ProgressPanel.Visibility = state is UpdateDialogState.Progress or UpdateDialogState.Installing
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
    }

    private async void OnPrimaryActionClicked(object sender, WpfRoutedEventArgs e)
    {
        switch (_state)
        {
            case UpdateDialogState.Available when _currentResult is not null:
                await StartDownloadAndInstallAsync(_currentResult);
                break;

            case UpdateDialogState.AuthenticationRequired:
            case UpdateDialogState.ErrorWithSettings:
                _openSettingsAction();
                Close();
                break;

            case UpdateDialogState.UpToDate:
            case UpdateDialogState.Error:
                await RunUpdateCheckAsync();
                break;
        }
    }

    private void OnSecondaryActionClicked(object sender, WpfRoutedEventArgs e)
    {
        if (_state == UpdateDialogState.Progress)
        {
            CancelActiveOperation();
            return;
        }

        if (_state == UpdateDialogState.Checking)
        {
            CancelActiveOperation();
            Close();
            return;
        }

        Close();
    }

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
            _logger.LogWarning(LogCategory, $"Could not open GitHub release page: {ex.Message}");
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

    private static string FormatVersionLabel(string version)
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

    private enum UpdateDialogState
    {
        Checking,
        UpToDate,
        Available,
        AuthenticationRequired,
        Error,
        ErrorWithSettings,
        Progress,
        Installing
    }
}
