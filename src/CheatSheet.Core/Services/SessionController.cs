using System.Diagnostics;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;

namespace CheatSheet.Core.Services;

public sealed class SessionController : IDisposable
{
    private const int MinimumSelectionDimensionPixels = 4;

    private readonly IHotkeyManager _hotkeyManager;
    private readonly IOverlayPresenter _overlayPresenter;
    private readonly IScreenCapturer _screenCapturer;
    private readonly IAiVisionClient _aiVisionClient;
    private readonly ISettingsStore _settingsStore;
    private readonly ISecretProtector _secretProtector;
    private readonly IPromptHistoryStore _historyStore;
    private readonly IAppLogger _logger;
    private readonly IClipboardService? _clipboardService;
    private readonly object _stateLock = new();

    private CancellationTokenSource? _activeRequestCts;
    private SolverResult? _activeDisplayedResult;
    private bool _disposed;

    public SessionController(
        IHotkeyManager hotkeyManager,
        IOverlayPresenter overlayPresenter,
        IScreenCapturer screenCapturer,
        IAiVisionClient aiVisionClient,
        ISettingsStore settingsStore,
        ISecretProtector secretProtector,
        IPromptHistoryStore? historyStore = null,
        IAppLogger? logger = null,
        IClipboardService? clipboardService = null)
    {
        ArgumentNullException.ThrowIfNull(hotkeyManager);
        ArgumentNullException.ThrowIfNull(overlayPresenter);
        ArgumentNullException.ThrowIfNull(screenCapturer);
        ArgumentNullException.ThrowIfNull(aiVisionClient);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(secretProtector);

        _hotkeyManager = hotkeyManager;
        _overlayPresenter = overlayPresenter;
        _screenCapturer = screenCapturer;
        _aiVisionClient = aiVisionClient;
        _settingsStore = settingsStore;
        _secretProtector = secretProtector;
        _historyStore = historyStore ?? new InMemoryPromptHistoryStore();
        _logger = logger ?? new InMemoryAppLogger();
        _clipboardService = clipboardService;

        CurrentState = SessionState.Idle;
        CurrentSettings = new AppSettings();

        _hotkeyManager.CaptureRequested += OnCaptureRequested;
        _hotkeyManager.DismissRequested += OnDismissRequested;
        _hotkeyManager.CopyAnswerRequested += OnCopyAnswerRequested;
        _hotkeyManager.ToggleExplanationRequested += OnToggleExplanationRequested;
        _hotkeyManager.TogglePinRequested += OnTogglePinRequested;
        _overlayPresenter.RegionSelected += OnRegionSelected;
        _overlayPresenter.SelectionCancelled += OnSelectionCancelled;
    }

    public event EventHandler<AppSettings>? SettingsChanged;

    public SessionState CurrentState { get; private set; }
    public AppSettings CurrentSettings { get; private set; }
    public IPromptHistoryStore HistoryStore => _historyStore;
    public IAppLogger Logger => _logger;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AppSettings loadedSettings = _settingsStore.Load() ?? new AppSettings();
        CurrentSettings = loadedSettings;

        RegisterValidHotkeys(loadedSettings);
        _overlayPresenter.ApplySettings(loadedSettings);
        _logger.LogInfo("Startup", $"Session started. {FormatModelRoutingSummary(loadedSettings)}");
        SettingsChanged?.Invoke(this, loadedSettings);
    }

    public void TriggerCapture()
    {
        SessionState previousState;
        CancellationTokenSource? requestToCancel;

        lock (_stateLock)
        {
            if (_disposed || CurrentState == SessionState.Selecting)
            {
                return;
            }

            previousState = CurrentState;
            requestToCancel = DetachActiveRequestUnsafe();
            _activeDisplayedResult = null;
            CurrentState = SessionState.Selecting;
        }

        CancelSafely(requestToCancel);

        if (previousState is SessionState.Analyzing or SessionState.ShowingAnswer)
        {
            _overlayPresenter.HideAnswerOverlay();
        }
        else if (previousState == SessionState.Idle)
        {
            _hotkeyManager.EnableEscapeDismiss();
        }

        if (previousState == SessionState.ShowingAnswer)
        {
            _hotkeyManager.DisableOverlayActionHotkeys();
        }

        _logger.LogInfo("Capture", "Selection overlay opened.");
        _overlayPresenter.ShowSelectionOverlay();
    }

    public void DismissActiveOverlay()
    {
        SessionState previousState;
        CancellationTokenSource? requestToCancel;

        lock (_stateLock)
        {
            if (_disposed || CurrentState == SessionState.Idle)
            {
                return;
            }

            previousState = CurrentState;
            requestToCancel = DetachActiveRequestUnsafe();
            _activeDisplayedResult = null;
            CurrentState = SessionState.Idle;
        }

        CancelSafely(requestToCancel);
        HideOverlayForState(previousState);
        if (previousState == SessionState.ShowingAnswer)
        {
            _hotkeyManager.DisableOverlayActionHotkeys();
        }

        _hotkeyManager.DisableEscapeDismiss();
        _logger.LogInfo("Dismiss", $"Dismissed overlay from {previousState} state.");
    }

    public void ShowHistoryEntryOnOverlay(PromptHistoryEntry entry)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(entry);

        SessionState previousState;
        CancellationTokenSource? requestToCancel;
        AppSettings settingsSnapshot;
        SolverResult replayResult = BuildReplaySolverResult(entry);

        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            previousState = CurrentState;
            requestToCancel = DetachActiveRequestUnsafe();
            _activeDisplayedResult = replayResult;
            CurrentState = SessionState.ShowingAnswer;
            settingsSnapshot = CurrentSettings;
        }

        CancelSafely(requestToCancel);

        if (previousState == SessionState.Selecting)
        {
            _overlayPresenter.HideSelectionOverlay();
        }
        else if (previousState == SessionState.Idle)
        {
            _hotkeyManager.EnableEscapeDismiss();
        }

        if (previousState != SessionState.ShowingAnswer)
        {
            _hotkeyManager.EnableOverlayActionHotkeys();
        }

        _overlayPresenter.ShowResult(replayResult, settingsSnapshot);
        _logger.LogInfo("History", $"Displayed history entry ({entry.ModelUsed}) on overlay.");
    }

    public void SetPromptMode(PromptMode mode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AppSettings updatedSettings = CurrentSettings with { PromptMode = mode };
        _settingsStore.Save(updatedSettings);
        CurrentSettings = updatedSettings;

        _overlayPresenter.ApplySettings(updatedSettings);
        _logger.LogInfo("Settings", $"Prompt mode set to {mode}.");
        SettingsChanged?.Invoke(this, updatedSettings);
    }

    public void ApplyAndSaveSettings(AppSettings updatedSettings)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(updatedSettings);

        AppSettings previousSettings = CurrentSettings;
        _settingsStore.Save(updatedSettings);
        CurrentSettings = updatedSettings;

        UpdateChangedHotkeys(previousSettings, updatedSettings);
        _overlayPresenter.ApplySettings(updatedSettings);
        _logger.LogInfo("Settings", $"Settings saved. {FormatModelRoutingSummary(updatedSettings)}");
        SettingsChanged?.Invoke(this, updatedSettings);
    }

    public void Dispose()
    {
        SessionState previousState;
        CancellationTokenSource? requestToCancel;

        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            previousState = CurrentState;
            requestToCancel = DetachActiveRequestUnsafe();
            _activeDisplayedResult = null;
            CurrentState = SessionState.Idle;
        }

        _hotkeyManager.CaptureRequested -= OnCaptureRequested;
        _hotkeyManager.DismissRequested -= OnDismissRequested;
        _hotkeyManager.CopyAnswerRequested -= OnCopyAnswerRequested;
        _hotkeyManager.ToggleExplanationRequested -= OnToggleExplanationRequested;
        _hotkeyManager.TogglePinRequested -= OnTogglePinRequested;
        _overlayPresenter.RegionSelected -= OnRegionSelected;
        _overlayPresenter.SelectionCancelled -= OnSelectionCancelled;

        CancelSafely(requestToCancel);

        if (previousState != SessionState.Idle)
        {
            HideOverlayForState(previousState);
            if (previousState == SessionState.ShowingAnswer)
            {
                _hotkeyManager.DisableOverlayActionHotkeys();
            }

            _hotkeyManager.DisableEscapeDismiss();
        }
    }

    private void OnCaptureRequested(object? sender, EventArgs e) => TriggerCapture();

    private void OnDismissRequested(object? sender, EventArgs e) => DismissActiveOverlay();

    private void OnCopyAnswerRequested(object? sender, EventArgs e)
    {
        string? answerToCopy = null;
        lock (_stateLock)
        {
            if (_disposed || CurrentState != SessionState.ShowingAnswer)
            {
                return;
            }

            if (_activeDisplayedResult is { IsSuccess: true } displayed &&
                !string.IsNullOrWhiteSpace(displayed.FinalAnswer))
            {
                answerToCopy = displayed.FinalAnswer;
            }
        }

        if (answerToCopy is null || _clipboardService is null)
        {
            return;
        }

        try
        {
            _clipboardService.SetText(answerToCopy);
            _overlayPresenter.ShowCopiedFeedback();
            _logger.LogInfo("Overlay", "Copied answer to clipboard.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Overlay", $"Failed to copy answer to clipboard: {ex.Message}");
        }
    }

    private void OnToggleExplanationRequested(object? sender, EventArgs e)
    {
        lock (_stateLock)
        {
            if (_disposed || CurrentState != SessionState.ShowingAnswer)
            {
                return;
            }
        }

        _overlayPresenter.ToggleExplanationVisibility();
    }

    private void OnTogglePinRequested(object? sender, EventArgs e)
    {
        lock (_stateLock)
        {
            if (_disposed || CurrentState != SessionState.ShowingAnswer)
            {
                return;
            }
        }

        _overlayPresenter.TogglePinPosition();
    }

    private void OnSelectionCancelled(object? sender, EventArgs e)
    {
        lock (_stateLock)
        {
            if (_disposed || CurrentState != SessionState.Selecting)
            {
                return;
            }

            CurrentState = SessionState.Idle;
        }

        _overlayPresenter.HideSelectionOverlay();
        _hotkeyManager.DisableEscapeDismiss();
        _logger.LogInfo("Capture", "Region selection cancelled.");
    }

    private void OnRegionSelected(object? sender, ScreenRegion region)
    {
        AppSettings settingsSnapshot;

        lock (_stateLock)
        {
            if (_disposed || CurrentState != SessionState.Selecting)
            {
                return;
            }

            settingsSnapshot = CurrentSettings;
        }

        _overlayPresenter.HideSelectionOverlay();

        if (IsSelectionTooSmall(region))
        {
            _logger.LogInfo("Capture", $"Selection ignored ({region?.Width ?? 0}x{region?.Height ?? 0}px is below minimum size).");
            ReturnToIdleFromSelection();
            return;
        }

        string primaryApiKey = _secretProtector.UnprotectOrEmpty(
            settingsSnapshot.GetEncryptedApiKey(settingsSnapshot.PrimaryProvider));

        if (!HasUsableApiKey(settingsSnapshot, primaryApiKey))
        {
            _logger.LogWarning("Error", "Capture aborted: no AI API key is configured for the primary or fallback provider.");
            ShowImmediateFailure(
                SolverResult.Failure(
                    SolverErrorKind.MissingApiKey,
                    "No AI API key is configured. Open Settings to configure a provider."),
                settingsSnapshot);
            return;
        }

        if (!TryCaptureRegion(region, out byte[] pngBytes, out SolverResult? captureFailure))
        {
            _logger.LogError("Error", captureFailure!.ErrorMessage);
            ShowImmediateFailure(captureFailure!, settingsSnapshot);
            return;
        }

        string initialModelLabel = ResolveInitialModelLabel(settingsSnapshot, primaryApiKey);

        CancellationTokenSource requestCts = new();
        lock (_stateLock)
        {
            if (_disposed || CurrentState != SessionState.Selecting)
            {
                requestCts.Dispose();
                return;
            }

            _activeRequestCts = requestCts;
            CurrentState = SessionState.Analyzing;
        }

        _logger.LogInfo("Capture", $"Captured {region.Width}x{region.Height}px region ({pngBytes.Length} bytes). Analyzing with {initialModelLabel}...");
        _overlayPresenter.ShowThinking(settingsSnapshot, initialModelLabel);
        _ = SolveCapturedImageAsync(pngBytes, region, settingsSnapshot, primaryApiKey, initialModelLabel, requestCts);
    }

    private async Task SolveCapturedImageAsync(
        byte[] pngBytes,
        ScreenRegion region,
        AppSettings requestSettings,
        string apiKey,
        string initialModelLabel,
        CancellationTokenSource requestCts)
    {
        using (requestCts)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            ActiveModelTracker modelTracker = new(initialModelLabel);
            IProgress<string> activeModelProgress = new DirectProgress<string>(modelLabel =>
                HandleActiveModelProgress(modelLabel, requestCts, modelTracker));

            SolverResult result;
            try
            {
                result = await _aiVisionClient.SolveAsync(
                    pngBytes,
                    requestSettings,
                    apiKey,
                    requestCts.Token,
                    activeModelProgress);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInfo("Capture", "Solve request was cancelled.");
                return;
            }
            catch (Exception ex)
            {
                result = SolverResult.Failure(
                    SolverErrorKind.Unknown,
                    $"Unexpected error while solving: {ex.Message}",
                    initialModelLabel);
            }

            stopwatch.Stop();

            if (result.ErrorKind == SolverErrorKind.Cancelled)
            {
                HandleCancelledSolveResult(requestCts);
                return;
            }

            AppSettings latestSettings;
            bool shouldPresent;
            lock (_stateLock)
            {
                shouldPresent = !_disposed &&
                                ReferenceEquals(_activeRequestCts, requestCts) &&
                                !requestCts.IsCancellationRequested;

                latestSettings = CurrentSettings;
                if (shouldPresent)
                {
                    _activeRequestCts = null;
                    _activeDisplayedResult = result;
                    CurrentState = SessionState.ShowingAnswer;
                }
            }

            if (!shouldPresent)
            {
                return;
            }

            RecordAndLogSolveOutcome(result, requestSettings, initialModelLabel, region, stopwatch.ElapsedMilliseconds);
            _hotkeyManager.EnableOverlayActionHotkeys();
            _overlayPresenter.ShowResult(result, latestSettings);
        }
    }

    private void HandleCancelledSolveResult(CancellationTokenSource requestCts)
    {
        bool shouldResetToIdle;
        lock (_stateLock)
        {
            shouldResetToIdle = !_disposed && ReferenceEquals(_activeRequestCts, requestCts);
            if (shouldResetToIdle)
            {
                _activeRequestCts = null;
                CurrentState = SessionState.Idle;
            }
        }

        _logger.LogInfo("Capture", "Solve request was cancelled.");

        if (shouldResetToIdle)
        {
            _overlayPresenter.HideAnswerOverlay();
            _hotkeyManager.DisableEscapeDismiss();
        }
    }

    private void RecordAndLogSolveOutcome(
        SolverResult result,
        AppSettings requestSettings,
        string initialModelLabel,
        ScreenRegion region,
        long durationMs)
    {
        string primaryModel = requestSettings.ResolvePrimaryModelName();
        string modelUsed = string.IsNullOrWhiteSpace(result.ModelUsed) ? initialModelLabel : result.ModelUsed;

        PromptHistoryEntry entry = new(
            Id: Guid.NewGuid(),
            Timestamp: DateTimeOffset.UtcNow,
            PrimaryModel: primaryModel,
            ModelUsed: modelUsed,
            UsedFallback: result.UsedFallback,
            DurationMs: durationMs,
            IsSuccess: result.IsSuccess,
            FinalAnswer: result.FinalAnswer,
            Explanation: result.Explanation,
            ErrorKind: result.ErrorKind,
            ErrorMessage: result.ErrorMessage,
            RegionWidth: region.Width,
            RegionHeight: region.Height,
            Mode: requestSettings.PromptMode);

        _historyStore.Record(entry);

        if (result.IsSuccess)
        {
            _logger.LogInfo("Capture", $"Solve succeeded with {modelUsed} in {durationMs}ms.");
        }
        else
        {
            _logger.LogError("Error", $"Solve failed with {modelUsed} ({result.ErrorKind}) in {durationMs}ms: {result.ErrorMessage}");
        }
    }

    private void HandleActiveModelProgress(
        string modelLabel,
        CancellationTokenSource requestCts,
        ActiveModelTracker tracker)
    {
        if (string.IsNullOrWhiteSpace(modelLabel))
        {
            return;
        }

        string trimmedLabel = modelLabel.Trim();
        bool shouldUpdate;
        lock (_stateLock)
        {
            shouldUpdate = !_disposed &&
                           CurrentState == SessionState.Analyzing &&
                           ReferenceEquals(_activeRequestCts, requestCts) &&
                           !requestCts.IsCancellationRequested &&
                           tracker.TryAdvance(trimmedLabel);
        }

        if (shouldUpdate)
        {
            _overlayPresenter.UpdateThinkingModel(trimmedLabel);
        }
    }

    private static string ResolveInitialModelLabel(AppSettings settings, string primaryApiKey) =>
        IsProviderReady(settings.PrimaryProvider, primaryApiKey, settings)
            ? settings.ResolvePrimaryModelName()
            : settings.ResolveFallbackModelName();

    private static SolverResult BuildReplaySolverResult(PromptHistoryEntry entry)
    {
        if (entry.IsSuccess)
        {
            return SolverResult.Success(entry.FinalAnswer, entry.Explanation, entry.ModelUsed) with
            {
                UsedFallback = entry.UsedFallback
            };
        }

        SolverErrorKind errorKind = entry.ErrorKind == SolverErrorKind.None
            ? SolverErrorKind.Unknown
            : entry.ErrorKind;

        return SolverResult.Failure(errorKind, entry.ErrorMessage, entry.ModelUsed) with
        {
            UsedFallback = entry.UsedFallback
        };
    }

    private static string FormatModelRoutingSummary(AppSettings settings)
    {
        string fallbackSummary = settings.EnableFallback
            ? $"{settings.FallbackProvider} ({settings.ResolveFallbackModelName()})"
            : "Disabled";

        return $"Primary: {settings.PrimaryProvider} ({settings.ResolvePrimaryModelName()}), Fallback: {fallbackSummary}.";
    }

    private void ReturnToIdleFromSelection()
    {
        bool transitioned;
        lock (_stateLock)
        {
            transitioned = !_disposed && CurrentState == SessionState.Selecting;
            if (transitioned)
            {
                CurrentState = SessionState.Idle;
            }
        }

        if (transitioned)
        {
            _hotkeyManager.DisableEscapeDismiss();
        }
    }

    private void ShowImmediateFailure(SolverResult failureResult, AppSettings settings)
    {
        bool transitioned;
        lock (_stateLock)
        {
            transitioned = !_disposed && CurrentState == SessionState.Selecting;
            if (transitioned)
            {
                _activeDisplayedResult = failureResult;
                CurrentState = SessionState.ShowingAnswer;
            }
        }

        if (transitioned)
        {
            _hotkeyManager.EnableOverlayActionHotkeys();
            _overlayPresenter.ShowResult(failureResult, settings);
        }
    }

    private bool TryCaptureRegion(
        ScreenRegion region,
        out byte[] pngBytes,
        out SolverResult? failure)
    {
        try
        {
            pngBytes = _screenCapturer.CaptureRegionAsPng(region);
            if (pngBytes is null || pngBytes.Length == 0)
            {
                failure = SolverResult.Failure(
                    SolverErrorKind.Unknown,
                    "Screen capture returned an empty image.");
                return false;
            }

            failure = null;
            return true;
        }
        catch (Exception ex)
        {
            pngBytes = [];
            failure = SolverResult.Failure(
                SolverErrorKind.Unknown,
                $"Failed to capture screen region: {ex.Message}");
            return false;
        }
    }

    private bool HasUsableApiKey(AppSettings settings, string primaryApiKey)
    {
        if (IsProviderReady(settings.PrimaryProvider, primaryApiKey, settings))
        {
            return true;
        }

        if (!settings.EnableFallback)
        {
            return false;
        }

        string fallbackApiKey = _secretProtector.UnprotectOrEmpty(settings.GetEncryptedApiKey(settings.FallbackProvider));
        return IsProviderReady(settings.FallbackProvider, fallbackApiKey, settings);
    }

    private static bool IsProviderReady(AiProvider provider, string apiKey, AppSettings settings) =>
        !string.IsNullOrWhiteSpace(apiKey) ||
        (provider == AiProvider.OpenAiCompatible && AppSettings.IsLocalEndpoint(settings.OpenAiCompatibleBaseUrl));

    private void RegisterValidHotkeys(AppSettings settings)
    {
        if (settings.CaptureHotkey.IsValid)
        {
            RegisterCaptureHotkey(settings.CaptureHotkey);
        }

        if (settings.DismissHotkey.IsValid)
        {
            RegisterDismissHotkey(settings.DismissHotkey);
        }
    }

    private void UpdateChangedHotkeys(AppSettings previousSettings, AppSettings updatedSettings)
    {
        if (!Equals(previousSettings.CaptureHotkey, updatedSettings.CaptureHotkey) &&
            updatedSettings.CaptureHotkey.IsValid)
        {
            RegisterCaptureHotkey(updatedSettings.CaptureHotkey);
        }

        if (!Equals(previousSettings.DismissHotkey, updatedSettings.DismissHotkey) &&
            updatedSettings.DismissHotkey.IsValid)
        {
            RegisterDismissHotkey(updatedSettings.DismissHotkey);
        }
    }

    private void RegisterCaptureHotkey(HotkeyBinding binding)
    {
        string description = FormatHotkeyBinding(binding);
        if (_hotkeyManager.TryRegisterCaptureHotkey(binding))
        {
            _logger.LogInfo("Hotkeys", $"Capture hotkey registered ({description}).");
            return;
        }

        _logger.LogWarning("Hotkeys", $"Failed to register capture hotkey ({description}).");
    }

    private void RegisterDismissHotkey(HotkeyBinding binding)
    {
        string description = FormatHotkeyBinding(binding);
        if (_hotkeyManager.TryRegisterDismissHotkey(binding))
        {
            _logger.LogInfo("Hotkeys", $"Dismiss hotkey registered ({description}).");
            return;
        }

        _logger.LogWarning("Hotkeys", $"Failed to register dismiss hotkey ({description}).");
    }

    private static string FormatHotkeyBinding(HotkeyBinding binding) =>
        binding.Modifiers == KeyModifiers.None
            ? $"VK 0x{binding.VirtualKey:X2}"
            : $"{binding.Modifiers} + VK 0x{binding.VirtualKey:X2}";

    private void HideOverlayForState(SessionState state)
    {
        if (state == SessionState.Selecting)
        {
            _overlayPresenter.HideSelectionOverlay();
            return;
        }

        if (state is SessionState.Analyzing or SessionState.ShowingAnswer)
        {
            _overlayPresenter.HideAnswerOverlay();
        }
    }

    private CancellationTokenSource? DetachActiveRequestUnsafe()
    {
        CancellationTokenSource? detached = _activeRequestCts;
        _activeRequestCts = null;
        return detached;
    }

    private static bool IsSelectionTooSmall(ScreenRegion? region) =>
        region is null ||
        region.IsEmpty ||
        region.Width < MinimumSelectionDimensionPixels ||
        region.Height < MinimumSelectionDimensionPixels;

    private static void CancelSafely(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private sealed class ActiveModelTracker(string initialModelLabel)
    {
        private string _currentModelLabel = initialModelLabel;

        public bool TryAdvance(string nextModelLabel)
        {
            if (string.Equals(_currentModelLabel, nextModelLabel, StringComparison.Ordinal))
            {
                return false;
            }

            _currentModelLabel = nextModelLabel;
            return true;
        }
    }

    private sealed class DirectProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }
}
