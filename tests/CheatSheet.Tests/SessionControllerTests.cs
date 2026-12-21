using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class SessionControllerTests
{
    private static readonly ScreenRegion ValidRegion = new(100, 100, 240, 120);
    private static readonly byte[] CapturedPng = [0x89, 0x50, 0x4E, 0x47];

    [Fact]
    public void Start_LoadsSettingsRegistersHotkeysLogsStartupAndRaisesSettingsChanged()
    {
        AppSettings stored = new()
        {
            Opacity = 0.75,
            EncryptedApiKey = "enc:secret"
        };

        TestFixture fixture = new(stored);
        AppSettings? observedSettings = null;
        fixture.Controller.SettingsChanged += (_, settings) => observedSettings = settings;

        fixture.Controller.Start();

        Assert.Equal(SessionState.Idle, fixture.Controller.CurrentState);
        Assert.Equal(stored, fixture.Controller.CurrentSettings);
        Assert.Equal(stored, observedSettings);
        Assert.Equal(stored.CaptureHotkey, fixture.Hotkeys.RegisteredCaptureHotkey);
        Assert.Equal(stored.DismissHotkey, fixture.Hotkeys.RegisteredDismissHotkey);
        Assert.Equal(stored, fixture.Presenter.LastAppliedSettings);
        Assert.False(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.Contains(fixture.Logger.GetEntries(), e => e.Category == "Startup");
        Assert.Contains(fixture.Logger.GetEntries(), e => e.Category == "Hotkeys");
    }

    [Fact]
    public async Task FullCaptureFlow_TransitionsThroughAllStatesRecordsHistoryAndManagesEscapeLifecycle()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        TaskCompletionSource<SolverResult> pendingSolve = new();
        fixture.AiClient.SolveHandler = (_, _, _, _) => pendingSolve.Task;
        fixture.Controller.Start();

        fixture.Hotkeys.RaiseCaptureRequested();

        Assert.Equal(SessionState.Selecting, fixture.Controller.CurrentState);
        Assert.True(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.True(fixture.Presenter.IsSelectionOverlayVisible);

        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        Assert.Equal(SessionState.Analyzing, fixture.Controller.CurrentState);
        Assert.True(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.False(fixture.Presenter.IsSelectionOverlayVisible);
        Assert.True(fixture.Presenter.IsThinkingVisible);
        Assert.Equal(AppSettings.DefaultModelName, fixture.Presenter.LastThinkingModelLabel);
        Assert.Equal(["Capture", "ShowThinking"], fixture.CallOrder);

        SolverResult expectedResult = SolverResult.Success("39", "7 × 5 = 35, 4 + 35 = 39", "gemini-4-hydrogen");
        Task shownTask = fixture.Presenter.WaitForResultShownAsync();
        pendingSolve.SetResult(expectedResult);
        await shownTask;

        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);
        Assert.True(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.True(fixture.Hotkeys.AreOverlayActionHotkeysEnabled);
        Assert.Equal(expectedResult, fixture.Presenter.LastShownResult);

        PromptHistoryEntry recorded = Assert.Single(fixture.HistoryStore.GetEntries());
        Assert.True(recorded.IsSuccess);
        Assert.Equal("39", recorded.FinalAnswer);
        Assert.Equal("7 × 5 = 35, 4 + 35 = 39", recorded.Explanation);
        Assert.Equal("gemini-4-hydrogen", recorded.PrimaryModel);
        Assert.Equal("gemini-4-hydrogen", recorded.ModelUsed);
        Assert.False(recorded.UsedFallback);
        Assert.Equal(PromptMode.StudySolver, recorded.Mode);
        Assert.Equal(ValidRegion.Width, recorded.RegionWidth);
        Assert.Equal(ValidRegion.Height, recorded.RegionHeight);
        Assert.True(recorded.DurationMs >= 0);

        fixture.Hotkeys.RaiseDismissRequested();

        Assert.Equal(SessionState.Idle, fixture.Controller.CurrentState);
        Assert.False(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.False(fixture.Hotkeys.AreOverlayActionHotkeysEnabled);
        Assert.False(fixture.Presenter.IsAnswerOverlayVisible);
        Assert.Contains(fixture.Logger.GetEntries(), e => e.Category == "Dismiss");
    }

    [Fact]
    public async Task SolveFailure_RecordsFailedHistoryEntryAndLogsError()
    {
        TestFixture fixture = new(new AppSettings
        {
            PrimaryProvider = AiProvider.Gemini,
            PrimaryModelName = "gemini-4-hydrogen",
            EnableFallback = true,
            FallbackProvider = AiProvider.DeepSeek,
            FallbackModelName = "deepseek-flash",
            EncryptedApiKey = "enc:my-key",
            EncryptedDeepSeekApiKey = "enc:ds-key"
        });

        TaskCompletionSource<SolverResult> pendingSolve = new();
        fixture.AiClient.SolveHandler = (_, _, _, _) => pendingSolve.Task;
        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        SolverResult failureResult = SolverResult.Failure(
            SolverErrorKind.RateLimited,
            "Both providers rate limited",
            "deepseek-flash (fallback)") with { UsedFallback = true };

        Task shownTask = fixture.Presenter.WaitForResultShownAsync();
        pendingSolve.SetResult(failureResult);
        await shownTask;

        PromptHistoryEntry recorded = Assert.Single(fixture.HistoryStore.GetEntries());
        Assert.False(recorded.IsSuccess);
        Assert.Equal(SolverErrorKind.RateLimited, recorded.ErrorKind);
        Assert.Equal("Both providers rate limited", recorded.ErrorMessage);
        Assert.Equal("gemini-4-hydrogen", recorded.PrimaryModel);
        Assert.Equal("deepseek-flash (fallback)", recorded.ModelUsed);
        Assert.True(recorded.UsedFallback);
        Assert.Contains(fixture.Logger.GetEntries(), e => e.Level == AppLogLevel.Error && e.Category == "Error");
    }

    [Fact]
    public async Task SolveCancelledResult_SkipsHistoryAndReturnsToIdle()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        TaskCompletionSource<SolverResult> pendingSolve = new();
        fixture.AiClient.SolveHandler = (_, _, _, _) => pendingSolve.Task;

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        pendingSolve.SetResult(SolverResult.Failure(SolverErrorKind.Cancelled, "Cancelled", "gemini-4-hydrogen"));
        await Task.Yield();

        Assert.Empty(fixture.HistoryStore.GetEntries());
        Assert.Equal(SessionState.Idle, fixture.Controller.CurrentState);
        Assert.False(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.False(fixture.Presenter.IsAnswerOverlayVisible);
    }

    [Fact]
    public void ShowHistoryEntryOnOverlay_FromIdle_ShowsEntryEnablesEscapeAndEntersShowingAnswer()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        fixture.Controller.Start();

        PromptHistoryEntry historyEntry = new(
            Id: Guid.NewGuid(),
            Timestamp: DateTimeOffset.UtcNow,
            PrimaryModel: "gemini-4-hydrogen",
            ModelUsed: "deepseek-flash (fallback)",
            UsedFallback: true,
            DurationMs: 412,
            IsSuccess: true,
            FinalAnswer: "42",
            Explanation: "6 × 7 = 42",
            ErrorKind: SolverErrorKind.None,
            ErrorMessage: string.Empty,
            RegionWidth: 240,
            RegionHeight: 120);

        fixture.Controller.ShowHistoryEntryOnOverlay(historyEntry);

        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);
        Assert.True(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.True(fixture.Hotkeys.AreOverlayActionHotkeysEnabled);
        Assert.True(fixture.Presenter.IsAnswerOverlayVisible);
        Assert.NotNull(fixture.Presenter.LastShownResult);
        Assert.True(fixture.Presenter.LastShownResult!.IsSuccess);
        Assert.Equal("42", fixture.Presenter.LastShownResult.FinalAnswer);
        Assert.Equal("6 × 7 = 42", fixture.Presenter.LastShownResult.Explanation);
        Assert.Equal("deepseek-flash (fallback)", fixture.Presenter.LastShownResult.ModelUsed);
        Assert.True(fixture.Presenter.LastShownResult.UsedFallback);
        Assert.Contains(fixture.Logger.GetEntries(), e => e.Category == "History");
    }

    [Fact]
    public async Task ShowHistoryEntryOnOverlay_WhileAnalyzing_CancelsInFlightSolveAndShowsHistoryEntry()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        CancellationToken observedToken = default;
        TaskCompletionSource<SolverResult> pendingSolve = new();
        fixture.AiClient.SolveHandler = (_, _, _, token) =>
        {
            observedToken = token;
            return pendingSolve.Task;
        };

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        PromptHistoryEntry failedHistoryEntry = new(
            Id: Guid.NewGuid(),
            Timestamp: DateTimeOffset.UtcNow,
            PrimaryModel: "gemini-4-hydrogen",
            ModelUsed: "gemini-4-hydrogen",
            UsedFallback: false,
            DurationMs: 120,
            IsSuccess: false,
            FinalAnswer: string.Empty,
            Explanation: string.Empty,
            ErrorKind: SolverErrorKind.Timeout,
            ErrorMessage: "Timed out",
            RegionWidth: 100,
            RegionHeight: 80);

        fixture.Controller.ShowHistoryEntryOnOverlay(failedHistoryEntry);

        Assert.True(observedToken.IsCancellationRequested);
        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);
        Assert.NotNull(fixture.Presenter.LastShownResult);
        Assert.False(fixture.Presenter.LastShownResult!.IsSuccess);
        Assert.Equal(SolverErrorKind.Timeout, fixture.Presenter.LastShownResult.ErrorKind);

        pendingSolve.SetResult(SolverResult.Success("late", "ignored"));
        await Task.Yield();

        Assert.Empty(fixture.HistoryStore.GetEntries());
        Assert.Equal(SolverErrorKind.Timeout, fixture.Presenter.LastShownResult.ErrorKind);
    }

    [Fact]
    public void SelectionCancelled_DuringSelecting_ReturnsToIdleAndDisablesEscape()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();

        fixture.Presenter.RaiseSelectionCancelled();

        Assert.Equal(SessionState.Idle, fixture.Controller.CurrentState);
        Assert.False(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.False(fixture.Presenter.IsSelectionOverlayVisible);
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(50, 0)]
    [InlineData(3, 50)]
    [InlineData(50, 3)]
    public void RegionSelected_SmallerThanMinimumSize_CancelsBackToIdleWithoutCapturing(int width, int height)
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();

        fixture.Presenter.RaiseRegionSelected(new ScreenRegion(10, 10, width, height));

        Assert.Equal(SessionState.Idle, fixture.Controller.CurrentState);
        Assert.False(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.Equal(0, fixture.Capturer.CaptureCallCount);
        Assert.Equal(0, fixture.AiClient.SolveCallCount);
    }

    [Fact]
    public void RegionSelected_MissingApiKey_ShowsFriendlyMissingApiKeyResultWithoutCallingAi()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = string.Empty });
        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();

        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);
        Assert.True(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.NotNull(fixture.Presenter.LastShownResult);
        Assert.False(fixture.Presenter.LastShownResult!.IsSuccess);
        Assert.Equal(SolverErrorKind.MissingApiKey, fixture.Presenter.LastShownResult.ErrorKind);
        Assert.Equal(0, fixture.Capturer.CaptureCallCount);
        Assert.Equal(0, fixture.AiClient.SolveCallCount);
        Assert.Contains(fixture.Logger.GetEntries(), e => e.Level == AppLogLevel.Warning && e.Category == "Error");

        fixture.Controller.DismissActiveOverlay();
        Assert.Equal(SessionState.Idle, fixture.Controller.CurrentState);
        Assert.False(fixture.Hotkeys.IsEscapeDismissEnabled);
    }

    [Fact]
    public async Task RegionSelected_DeepSeekAsPrimaryWithOnlyDeepSeekKey_ProceedsWithCaptureAndPassesDeepSeekKey()
    {
        TestFixture fixture = new(new AppSettings
        {
            PrimaryProvider = AiProvider.DeepSeek,
            PrimaryModelName = "deepseek-flash",
            EnableFallback = false,
            EncryptedApiKey = string.Empty,
            EncryptedDeepSeekApiKey = "enc:ds-primary-key"
        });

        string? observedPrimaryKey = null;
        TaskCompletionSource<SolverResult> pendingSolve = new();
        fixture.AiClient.SolveHandler = (_, _, key, _) =>
        {
            observedPrimaryKey = key;
            return pendingSolve.Task;
        };

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        Assert.Equal(SessionState.Analyzing, fixture.Controller.CurrentState);
        Assert.Equal("deepseek-flash", fixture.Presenter.LastThinkingModelLabel);
        Assert.Equal("ds-primary-key", observedPrimaryKey);
        Assert.Equal(1, fixture.Capturer.CaptureCallCount);
        Assert.Equal(1, fixture.AiClient.SolveCallCount);

        Task shownTask = fixture.Presenter.WaitForResultShownAsync();
        pendingSolve.SetResult(SolverResult.Success("91", "Solved by DeepSeek primary", "deepseek-flash"));
        await shownTask;

        PromptHistoryEntry recorded = Assert.Single(fixture.HistoryStore.GetEntries());
        Assert.Equal("deepseek-flash", recorded.PrimaryModel);
        Assert.Equal("deepseek-flash", recorded.ModelUsed);
        Assert.False(recorded.UsedFallback);
    }

    [Fact]
    public void RegionSelected_DeepSeekAsPrimaryWithOnlyGeminiKeyAndFallbackDisabled_ShowsMissingApiKey()
    {
        TestFixture fixture = new(new AppSettings
        {
            PrimaryProvider = AiProvider.DeepSeek,
            PrimaryModelName = "deepseek-flash",
            EnableFallback = false,
            FallbackProvider = AiProvider.Gemini,
            EncryptedApiKey = "enc:gemini-only",
            EncryptedDeepSeekApiKey = string.Empty
        });

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);
        Assert.Equal(SolverErrorKind.MissingApiKey, fixture.Presenter.LastShownResult!.ErrorKind);
        Assert.Equal(0, fixture.Capturer.CaptureCallCount);
        Assert.Equal(0, fixture.AiClient.SolveCallCount);
    }

    [Fact]
    public async Task RegionSelected_DeepSeekFallbackOnlyConfigured_ProceedsWithCaptureAndSolve()
    {
        TestFixture fixture = new(new AppSettings
        {
            PrimaryProvider = AiProvider.Gemini,
            PrimaryModelName = AppSettings.DefaultModelName,
            EnableFallback = true,
            FallbackProvider = AiProvider.DeepSeek,
            FallbackModelName = AppSettings.DefaultDeepSeekModelName,
            EncryptedApiKey = string.Empty,
            EncryptedDeepSeekApiKey = "enc:ds-only"
        });

        string? observedPrimaryKey = null;
        TaskCompletionSource<SolverResult> pendingSolve = new();
        fixture.AiClient.SolveHandler = (_, _, key, _) =>
        {
            observedPrimaryKey = key;
            return pendingSolve.Task;
        };

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        Assert.Equal(SessionState.Analyzing, fixture.Controller.CurrentState);
        Assert.Equal(AppSettings.DefaultDeepSeekModelName, fixture.Presenter.LastThinkingModelLabel);
        Assert.Equal(1, fixture.Capturer.CaptureCallCount);
        Assert.Equal(1, fixture.AiClient.SolveCallCount);
        Assert.Equal(string.Empty, observedPrimaryKey);

        Task shownTask = fixture.Presenter.WaitForResultShownAsync();
        pendingSolve.SetResult(SolverResult.Success("84", "DeepSeek solved", "deepseek-flash") with { UsedFallback = true });
        await shownTask;

        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);
        Assert.Equal("84", fixture.Presenter.LastShownResult!.FinalAnswer);
    }

    [Fact]
    public void RegionSelected_DeepSeekKeyPresentButFallbackDisabledAndNoGeminiKey_ShowsMissingApiKey()
    {
        TestFixture fixture = new(new AppSettings
        {
            PrimaryProvider = AiProvider.Gemini,
            EnableFallback = false,
            EncryptedApiKey = string.Empty,
            EncryptedDeepSeekApiKey = "enc:ds-only"
        });

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);
        Assert.Equal(SolverErrorKind.MissingApiKey, fixture.Presenter.LastShownResult!.ErrorKind);
        Assert.Equal(0, fixture.Capturer.CaptureCallCount);
        Assert.Equal(0, fixture.AiClient.SolveCallCount);
    }

    [Fact]
    public async Task DismissActiveOverlay_DuringAnalyzing_CancelsRequestAndIgnoresLateResponseWithoutRecordingHistory()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        CancellationToken observedToken = default;
        TaskCompletionSource<SolverResult> pendingSolve = new();
        fixture.AiClient.SolveHandler = (_, _, _, token) =>
        {
            observedToken = token;
            return pendingSolve.Task;
        };

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        fixture.Controller.DismissActiveOverlay();

        Assert.True(observedToken.IsCancellationRequested);
        Assert.Equal(SessionState.Idle, fixture.Controller.CurrentState);
        Assert.False(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.False(fixture.Presenter.IsAnswerOverlayVisible);

        pendingSolve.SetResult(SolverResult.Success("late", "should be ignored"));
        await Task.Yield();

        Assert.Equal(SessionState.Idle, fixture.Controller.CurrentState);
        Assert.Null(fixture.Presenter.LastShownResult);
        Assert.Empty(fixture.HistoryStore.GetEntries());
    }

    [Fact]
    public async Task TriggerCapture_DuringAnalyzing_CancelsPreviousRequestAndStartsNewSelection()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        CancellationToken firstToken = default;
        TaskCompletionSource<SolverResult> firstSolve = new();
        fixture.AiClient.SolveHandler = (_, _, _, token) =>
        {
            firstToken = token;
            return firstSolve.Task;
        };

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        fixture.Controller.TriggerCapture();

        Assert.True(firstToken.IsCancellationRequested);
        Assert.Equal(SessionState.Selecting, fixture.Controller.CurrentState);
        Assert.True(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.True(fixture.Presenter.IsSelectionOverlayVisible);
        Assert.False(fixture.Presenter.IsAnswerOverlayVisible);

        firstSolve.SetResult(SolverResult.Success("stale", "stale"));
        await Task.Yield();

        Assert.Equal(SessionState.Selecting, fixture.Controller.CurrentState);
        Assert.Null(fixture.Presenter.LastShownResult);
        Assert.Empty(fixture.HistoryStore.GetEntries());
    }

    [Fact]
    public void TriggerCapture_DuringShowingAnswer_HidesOldAnswerAndEntersSelecting()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        fixture.AiClient.SolveHandler = (_, _, _, _) =>
            Task.FromResult(SolverResult.Success("10", "5 + 5 = 10"));

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);
        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);

        fixture.Controller.TriggerCapture();

        Assert.Equal(SessionState.Selecting, fixture.Controller.CurrentState);
        Assert.True(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.False(fixture.Hotkeys.AreOverlayActionHotkeysEnabled);
        Assert.True(fixture.Presenter.IsSelectionOverlayVisible);
        Assert.False(fixture.Presenter.IsAnswerOverlayVisible);
    }

    [Fact]
    public async Task OverlayActionHotkeys_WorkOnlyInShowingAnswerAndCopyAnswerGivesFeedback()
    {
        TestFixture fixture = new(new AppSettings
        {
            EncryptedApiKey = "enc:my-key",
            PromptMode = PromptMode.Translate
        });
        fixture.AiClient.SolveHandler = (_, _, _, _) =>
            Task.FromResult(SolverResult.Success("Bonjour", "French greeting", "gemini-4-hydrogen"));
        fixture.Controller.Start();

        // While Idle, action hotkeys are disabled and raising events does nothing.
        Assert.False(fixture.Hotkeys.AreOverlayActionHotkeysEnabled);
        fixture.Hotkeys.RaiseCopyAnswerRequested();
        fixture.Hotkeys.RaiseToggleExplanationRequested();
        fixture.Hotkeys.RaiseTogglePinRequested();
        Assert.Null(fixture.Clipboard.LastCopiedText);
        Assert.Equal(0, fixture.Presenter.ToggleExplanationCount);
        Assert.Equal(0, fixture.Presenter.TogglePinCount);

        fixture.Controller.TriggerCapture();
        Assert.False(fixture.Hotkeys.AreOverlayActionHotkeysEnabled);

        Task shownTask = fixture.Presenter.WaitForResultShownAsync();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);
        await shownTask;

        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);
        Assert.True(fixture.Hotkeys.AreOverlayActionHotkeysEnabled);
        Assert.Equal(PromptMode.Translate, Assert.Single(fixture.HistoryStore.GetEntries()).Mode);

        fixture.Hotkeys.RaiseCopyAnswerRequested();
        fixture.Hotkeys.RaiseToggleExplanationRequested();
        fixture.Hotkeys.RaiseTogglePinRequested();

        Assert.Equal("Bonjour", fixture.Clipboard.LastCopiedText);
        Assert.Equal(1, fixture.Presenter.CopiedFeedbackCount);
        Assert.Equal(1, fixture.Presenter.ToggleExplanationCount);
        Assert.Equal(1, fixture.Presenter.TogglePinCount);

        fixture.Controller.Dispose();
        Assert.False(fixture.Hotkeys.AreOverlayActionHotkeysEnabled);
    }

    [Fact]
    public void OverlayActionHotkeys_CopyAnswerDoesNothingForFailureResult()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = string.Empty });
        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);
        Assert.True(fixture.Hotkeys.AreOverlayActionHotkeysEnabled);

        fixture.Hotkeys.RaiseCopyAnswerRequested();

        Assert.Null(fixture.Clipboard.LastCopiedText);
        Assert.Equal(0, fixture.Presenter.CopiedFeedbackCount);
    }

    [Fact]
    public void SetPromptMode_PersistsAppliesLogsAndRaisesSettingsChanged()
    {
        TestFixture fixture = new(new AppSettings { PromptMode = PromptMode.StudySolver });
        fixture.Controller.Start();
        AppSettings? observed = null;
        fixture.Controller.SettingsChanged += (_, s) => observed = s;

        fixture.Controller.SetPromptMode(PromptMode.CodeExplainer);

        Assert.Equal(PromptMode.CodeExplainer, fixture.Controller.CurrentSettings.PromptMode);
        Assert.Equal(PromptMode.CodeExplainer, fixture.SettingsStore.SavedSettings!.PromptMode);
        Assert.Equal(PromptMode.CodeExplainer, fixture.Presenter.LastAppliedSettings!.PromptMode);
        Assert.Equal(PromptMode.CodeExplainer, observed!.PromptMode);
        Assert.Contains(fixture.Logger.GetEntries(), e => e.Category == "Settings" && e.Message.Contains("CodeExplainer"));
    }

    [Fact]
    public async Task RegionSelected_LocalOpenAiCompatiblePrimaryWithoutApiKey_ProceedsWithCaptureAndUsesPrimaryModelLabel()
    {
        TestFixture fixture = new(new AppSettings
        {
            PrimaryProvider = AiProvider.OpenAiCompatible,
            PrimaryModelName = "gemma3:12b",
            OpenAiCompatibleBaseUrl = "http://localhost:11434/v1",
            EncryptedOpenAiCompatibleApiKey = string.Empty,
            EnableFallback = false
        });

        TaskCompletionSource<SolverResult> pendingSolve = new();
        fixture.AiClient.SolveHandler = (_, _, _, _) => pendingSolve.Task;
        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        Assert.Equal(SessionState.Analyzing, fixture.Controller.CurrentState);
        Assert.Equal("gemma3:12b", fixture.Presenter.LastThinkingModelLabel);
        Assert.Equal(1, fixture.Capturer.CaptureCallCount);
        Assert.Equal(1, fixture.AiClient.SolveCallCount);

        Task shownTask = fixture.Presenter.WaitForResultShownAsync();
        pendingSolve.SetResult(SolverResult.Success("ok", "local", "gemma3:12b"));
        await shownTask;

        Assert.Equal(SessionState.ShowingAnswer, fixture.Controller.CurrentState);
    }

    [Fact]
    public void RegionSelected_LocalOpenAiCompatibleFallbackWithoutApiKey_ProceedsWithCapture()
    {
        TestFixture fixture = new(new AppSettings
        {
            PrimaryProvider = AiProvider.Gemini,
            EncryptedApiKey = string.Empty,
            EnableFallback = true,
            FallbackProvider = AiProvider.OpenAiCompatible,
            FallbackModelName = "qwen2.5vl:7b",
            OpenAiCompatibleBaseUrl = "http://127.0.0.1:11434/v1",
            EncryptedOpenAiCompatibleApiKey = string.Empty
        });

        fixture.AiClient.SolveHandler = (_, _, _, _) =>
            Task.FromResult(SolverResult.Success("ok", "local fallback", "qwen2.5vl:7b") with { UsedFallback = true });
        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        Assert.Equal(1, fixture.Capturer.CaptureCallCount);
        Assert.Equal(1, fixture.AiClient.SolveCallCount);
    }

    [Fact]
    public void ApplyAndSaveSettings_PersistsUpdatesOnlyChangedHotkeysLogsAndRaisesSettingsChanged()
    {
        TestFixture fixture = new(new AppSettings());
        fixture.Controller.Start();

        AppSettings? observedChangedSettings = null;
        fixture.Controller.SettingsChanged += (_, settings) => observedChangedSettings = settings;

        int initialCaptureRegisters = fixture.Hotkeys.CaptureRegisterCount;
        int initialDismissRegisters = fixture.Hotkeys.DismissRegisterCount;

        HotkeyBinding newCapture = new(KeyModifiers.Control | KeyModifiers.Shift, 0x51);
        AppSettings updated = fixture.Controller.CurrentSettings with
        {
            Opacity = 0.65,
            MaxWidth = 480,
            CaptureHotkey = newCapture
        };

        fixture.Controller.ApplyAndSaveSettings(updated);

        Assert.Equal(updated, fixture.SettingsStore.SavedSettings);
        Assert.Equal(updated, fixture.Controller.CurrentSettings);
        Assert.Equal(updated, observedChangedSettings);
        Assert.Equal(updated, fixture.Presenter.LastAppliedSettings);
        Assert.Equal(initialCaptureRegisters + 1, fixture.Hotkeys.CaptureRegisterCount);
        Assert.Equal(newCapture, fixture.Hotkeys.RegisteredCaptureHotkey);
        Assert.Equal(initialDismissRegisters, fixture.Hotkeys.DismissRegisterCount);
        Assert.Contains(fixture.Logger.GetEntries(), e => e.Category == "Settings");
    }

    [Fact]
    public void Dispose_WhileAnalyzing_CancelsRequestDisablesEscapeAndIgnoresFutureEvents()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        CancellationToken observedToken = default;
        TaskCompletionSource<SolverResult> pendingSolve = new();
        fixture.AiClient.SolveHandler = (_, _, _, token) =>
        {
            observedToken = token;
            return pendingSolve.Task;
        };

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        fixture.Controller.Dispose();

        Assert.True(observedToken.IsCancellationRequested);
        Assert.Equal(SessionState.Idle, fixture.Controller.CurrentState);
        Assert.False(fixture.Hotkeys.IsEscapeDismissEnabled);
        Assert.False(fixture.Presenter.IsAnswerOverlayVisible);

        fixture.Hotkeys.RaiseCaptureRequested();
        Assert.Equal(SessionState.Idle, fixture.Controller.CurrentState);
    }

    [Fact]
    public async Task ActiveModelProgress_DuringFallback_UpdatesThinkingModelLive()
    {
        TestFixture fixture = new(new AppSettings
        {
            EncryptedApiKey = "enc:my-key",
            EnableFallback = true,
            EncryptedDeepSeekApiKey = "enc:ds-key"
        });

        TaskCompletionSource<SolverResult> pendingSolve = new();
        IProgress<string>? capturedProgress = null;
        fixture.AiClient.SolveWithProgressHandler = (_, _, _, _, progress) =>
        {
            capturedProgress = progress;
            return pendingSolve.Task;
        };

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        Assert.Equal("gemini-4-hydrogen", fixture.Presenter.LastThinkingModelLabel);
        Assert.NotNull(capturedProgress);

        capturedProgress!.Report("gemini-4-hydrogen");
        Assert.Empty(fixture.Presenter.ThinkingModelUpdates);

        capturedProgress.Report("deepseek-flash (fallback)");
        Assert.Equal(["deepseek-flash (fallback)"], fixture.Presenter.ThinkingModelUpdates);
        Assert.Equal("deepseek-flash (fallback)", fixture.Presenter.LastThinkingModelLabel);

        Task shownTask = fixture.Presenter.WaitForResultShownAsync();
        pendingSolve.SetResult(SolverResult.Success("39", "Solved", "deepseek-flash (fallback)") with { UsedFallback = true });
        await shownTask;

        Assert.Equal("deepseek-flash (fallback)", fixture.Presenter.LastShownResult!.ModelUsed);
    }

    [Fact]
    public async Task ActiveModelProgress_AfterDismissOrRecapture_IgnoresStaleModelUpdates()
    {
        TestFixture fixture = new(new AppSettings { EncryptedApiKey = "enc:my-key" });
        TaskCompletionSource<SolverResult> firstSolve = new();
        IProgress<string>? firstProgress = null;
        fixture.AiClient.SolveWithProgressHandler = (_, _, _, _, progress) =>
        {
            firstProgress = progress;
            return firstSolve.Task;
        };

        fixture.Controller.Start();
        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);

        fixture.Controller.DismissActiveOverlay();
        firstProgress!.Report("deepseek-flash (fallback)");

        Assert.Empty(fixture.Presenter.ThinkingModelUpdates);

        // Start a second capture, then trigger a new capture to cancel it while analyzing.
        TaskCompletionSource<SolverResult> secondSolve = new();
        IProgress<string>? secondProgress = null;
        fixture.AiClient.SolveWithProgressHandler = (_, _, _, _, progress) =>
        {
            secondProgress = progress;
            return secondSolve.Task;
        };

        fixture.Controller.TriggerCapture();
        fixture.Presenter.RaiseRegionSelected(ValidRegion);
        fixture.Controller.TriggerCapture();

        secondProgress!.Report("deepseek-flash (fallback)");
        Assert.Empty(fixture.Presenter.ThinkingModelUpdates);

        firstSolve.SetResult(SolverResult.Success("1", "stale"));
        secondSolve.SetResult(SolverResult.Success("2", "stale"));
        await Task.Yield();
    }

    private sealed class TestFixture : IDisposable
    {
        public TestFixture(AppSettings initialSettings)
        {
            CallOrder = [];
            Hotkeys = new FakeHotkeyManager();
            Presenter = new FakeOverlayPresenter(CallOrder);
            Capturer = new FakeScreenCapturer(CallOrder);
            AiClient = new FakeAiVisionClient();
            SettingsStore = new FakeSettingsStore(initialSettings);
            SecretProtector = new FakeSecretProtector();
            HistoryStore = new InMemoryPromptHistoryStore();
            Logger = new InMemoryAppLogger();
            Clipboard = new FakeClipboardService();

            Controller = new SessionController(
                Hotkeys,
                Presenter,
                Capturer,
                AiClient,
                SettingsStore,
                SecretProtector,
                HistoryStore,
                Logger,
                Clipboard);
        }

        public List<string> CallOrder { get; }
        public FakeHotkeyManager Hotkeys { get; }
        public FakeOverlayPresenter Presenter { get; }
        public FakeScreenCapturer Capturer { get; }
        public FakeAiVisionClient AiClient { get; }
        public FakeSettingsStore SettingsStore { get; }
        public FakeSecretProtector SecretProtector { get; }
        public InMemoryPromptHistoryStore HistoryStore { get; }
        public InMemoryAppLogger Logger { get; }
        public FakeClipboardService Clipboard { get; }
        public SessionController Controller { get; }

        public void Dispose() => Controller.Dispose();
    }

    private sealed class FakeHotkeyManager : IHotkeyManager
    {
        public event EventHandler? CaptureRequested;
        public event EventHandler? DismissRequested;
        public event EventHandler? CopyAnswerRequested;
        public event EventHandler? ToggleExplanationRequested;
        public event EventHandler? TogglePinRequested;

        public HotkeyBinding? RegisteredCaptureHotkey { get; private set; }
        public HotkeyBinding? RegisteredDismissHotkey { get; private set; }
        public int CaptureRegisterCount { get; private set; }
        public int DismissRegisterCount { get; private set; }
        public bool IsEscapeDismissEnabled { get; private set; }
        public bool AreOverlayActionHotkeysEnabled { get; private set; }

        public bool TryRegisterCaptureHotkey(HotkeyBinding binding)
        {
            RegisteredCaptureHotkey = binding;
            CaptureRegisterCount++;
            return true;
        }

        public bool TryRegisterDismissHotkey(HotkeyBinding binding)
        {
            RegisteredDismissHotkey = binding;
            DismissRegisterCount++;
            return true;
        }

        public void UnregisterAll()
        {
            RegisteredCaptureHotkey = null;
            RegisteredDismissHotkey = null;
        }

        public void EnableEscapeDismiss() => IsEscapeDismissEnabled = true;

        public void DisableEscapeDismiss() => IsEscapeDismissEnabled = false;

        public void EnableOverlayActionHotkeys() => AreOverlayActionHotkeysEnabled = true;

        public void DisableOverlayActionHotkeys() => AreOverlayActionHotkeysEnabled = false;

        public void RaiseCaptureRequested() => CaptureRequested?.Invoke(this, EventArgs.Empty);

        public void RaiseDismissRequested() => DismissRequested?.Invoke(this, EventArgs.Empty);

        public void RaiseCopyAnswerRequested() => CopyAnswerRequested?.Invoke(this, EventArgs.Empty);

        public void RaiseToggleExplanationRequested() => ToggleExplanationRequested?.Invoke(this, EventArgs.Empty);

        public void RaiseTogglePinRequested() => TogglePinRequested?.Invoke(this, EventArgs.Empty);

        public void Dispose()
        {
        }
    }

    private sealed class FakeOverlayPresenter(List<string> callOrder) : IOverlayPresenter
    {
        private TaskCompletionSource? _resultShownSignal;

        public event EventHandler<ScreenRegion>? RegionSelected;
        public event EventHandler? SelectionCancelled;

        public bool IsSelectionOverlayVisible { get; private set; }
        public bool IsThinkingVisible { get; private set; }
        public bool IsAnswerOverlayVisible { get; private set; }
        public string LastThinkingModelLabel { get; private set; } = string.Empty;
        public List<string> ThinkingModelUpdates { get; } = [];
        public SolverResult? LastShownResult { get; private set; }
        public AppSettings? LastAppliedSettings { get; private set; }
        public int ToggleExplanationCount { get; private set; }
        public int TogglePinCount { get; private set; }
        public int CopiedFeedbackCount { get; private set; }

        public void ShowSelectionOverlay() => IsSelectionOverlayVisible = true;

        public void HideSelectionOverlay() => IsSelectionOverlayVisible = false;

        public void ShowThinking(AppSettings settings, string activeModelLabel = "")
        {
            callOrder.Add("ShowThinking");
            IsThinkingVisible = true;
            IsAnswerOverlayVisible = true;
            LastThinkingModelLabel = activeModelLabel;
        }

        public void UpdateThinkingModel(string activeModelLabel)
        {
            LastThinkingModelLabel = activeModelLabel;
            ThinkingModelUpdates.Add(activeModelLabel);
        }

        public void ShowResult(SolverResult result, AppSettings settings)
        {
            IsThinkingVisible = false;
            IsAnswerOverlayVisible = true;
            LastShownResult = result;
            _resultShownSignal?.TrySetResult();
        }

        public void HideAnswerOverlay()
        {
            IsThinkingVisible = false;
            IsAnswerOverlayVisible = false;
        }

        public void ToggleExplanationVisibility() => ToggleExplanationCount++;

        public void TogglePinPosition() => TogglePinCount++;

        public void ShowCopiedFeedback() => CopiedFeedbackCount++;

        public void ApplySettings(AppSettings settings) => LastAppliedSettings = settings;

        public void RaiseRegionSelected(ScreenRegion region) => RegionSelected?.Invoke(this, region);

        public void RaiseSelectionCancelled() => SelectionCancelled?.Invoke(this, EventArgs.Empty);

        public Task WaitForResultShownAsync()
        {
            _resultShownSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _resultShownSignal.Task;
        }
    }

    private sealed class FakeScreenCapturer(List<string> callOrder) : IScreenCapturer
    {
        public int CaptureCallCount { get; private set; }

        public byte[] CaptureRegionAsPng(ScreenRegion region)
        {
            CaptureCallCount++;
            callOrder.Add("Capture");
            return CapturedPng;
        }
    }

    private sealed class FakeAiVisionClient : IAiVisionClient
    {
        public int SolveCallCount { get; private set; }
        public Func<byte[], AppSettings, string, CancellationToken, Task<SolverResult>> SolveHandler { get; set; } =
            (_, _, _, _) => Task.FromResult(SolverResult.Success("42", "Default explanation"));

        public Func<byte[], AppSettings, string, CancellationToken, IProgress<string>?, Task<SolverResult>>? SolveWithProgressHandler { get; set; }

        public Task<SolverResult> SolveAsync(
            byte[] pngImageBytes,
            AppSettings settings,
            string apiKey,
            CancellationToken cancellationToken = default,
            IProgress<string>? activeModelProgress = null)
        {
            SolveCallCount++;
            if (SolveWithProgressHandler is not null)
            {
                return SolveWithProgressHandler(pngImageBytes, settings, apiKey, cancellationToken, activeModelProgress);
            }

            return SolveHandler(pngImageBytes, settings, apiKey, cancellationToken);
        }

        public Task<ConnectionTestResult> TestConnectionAsync(
            AiProvider provider,
            string modelName,
            AppSettings settings,
            string apiKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ConnectionTestResult.Success(modelName, 10, "OK"));
    }

    private sealed class FakeClipboardService : IClipboardService
    {
        public string? LastCopiedText { get; private set; }

        public void SetText(string text) => LastCopiedText = text;
    }

    private sealed class FakeSettingsStore(AppSettings initialSettings) : ISettingsStore
    {
        public AppSettings? SavedSettings { get; private set; }

        public AppSettings Load() => initialSettings;

        public void Save(AppSettings settings) => SavedSettings = settings;
    }

    private sealed class FakeSecretProtector : ISecretProtector
    {
        public string Protect(string plainText) =>
            string.IsNullOrEmpty(plainText) ? string.Empty : $"enc:{plainText}";

        public string Unprotect(string protectedData) =>
            protectedData.StartsWith("enc:", StringComparison.Ordinal)
                ? protectedData[4..]
                : string.Empty;
    }
}
