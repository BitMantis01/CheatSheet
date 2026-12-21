using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using CheatSheet.App.Storage;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfButton = System.Windows.Controls.Button;
using WpfClipboard = System.Windows.Clipboard;
using WpfColor = System.Windows.Media.Color;
using WpfRoutedEventArgs = System.Windows.RoutedEventArgs;
using WpfSelectionChangedEventArgs = System.Windows.Controls.SelectionChangedEventArgs;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfTextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;
using WpfVisibility = System.Windows.Visibility;
using WpfWindow = System.Windows.Window;

namespace CheatSheet.App.UI;

public partial class MainWindow : WpfWindow
{
    private const int CopyFeedbackDurationMilliseconds = 1400;

    private static readonly IReadOnlyList<LogLevelFilterOption> LogLevelOptions =
    [
        new("All", null),
        new("Info", AppLogLevel.Info),
        new("Warning", AppLogLevel.Warning),
        new("Error", AppLogLevel.Error)
    ];

    private static readonly WpfBrush ActiveFallbackDotBrush = CreateFrozenBrush(0xFB, 0xBF, 0x24);
    private static readonly WpfBrush InactiveFallbackDotBrush = CreateFrozenBrush(0x64, 0x74, 0x8B);
    private static readonly WpfBrush ActiveFallbackTextBrush = CreateFrozenBrush(0xFE, 0xF3, 0xC7);
    private static readonly WpfBrush InactiveFallbackTextBrush = CreateFrozenBrush(0x94, 0xA3, 0xB8);
    private static readonly WpfBrush ActiveFallbackBorderBrush = CreateFrozenBrush(0x78, 0x45, 0x0F);
    private static readonly WpfBrush InactiveFallbackBorderBrush = CreateFrozenBrush(0x29, 0x36, 0x4B);
    private static readonly WpfBrush SuccessBadgeBg = CreateFrozenBrush(0x0D, 0x33, 0x29);
    private static readonly WpfBrush SuccessBadgeFg = CreateFrozenBrush(0x34, 0xD3, 0x99);
    private static readonly WpfBrush ErrorBadgeBg = CreateFrozenBrush(0x3F, 0x15, 0x18);
    private static readonly WpfBrush ErrorBadgeFg = CreateFrozenBrush(0xF8, 0x71, 0x71);
    private static readonly WpfBrush UpdateAvailableBg = CreateFrozenBrush(0x0C, 0x2A, 0x40);
    private static readonly WpfBrush UpdateAvailableBorder = CreateFrozenBrush(0x38, 0xBD, 0xF8);
    private static readonly WpfBrush UpdateAvailableFg = CreateFrozenBrush(0xE0, 0xF2, 0xFE);

    private readonly SessionController _sessionController;
    private readonly IPromptHistoryStore _historyStore;
    private readonly IAppLogger _logger;
    private readonly string _logDirectoryPath;
    private readonly Action _openSettingsAction;

    private readonly List<HistoryEntryViewModel> _allHistoryItems = [];
    private readonly ObservableCollection<HistoryEntryViewModel> _filteredHistoryItems = [];
    private readonly List<LogEntryViewModel> _allLogItems = [];
    private readonly ObservableCollection<LogEntryViewModel> _filteredLogItems = [];

    // Must start true so XAML SelectionChanged/TextChanged events during InitializeComponent()
    // never touch uninitialized controls.
    private bool _isInitializing = true;
    private bool _allowRealClose;

    public MainWindow(
        SessionController sessionController,
        IPromptHistoryStore historyStore,
        IAppLogger logger,
        string logDirectoryPath,
        Action openSettingsAction,
        string currentVersion = "1.0.0")
    {
        _sessionController = sessionController ?? throw new ArgumentNullException(nameof(sessionController));
        _historyStore = historyStore ?? throw new ArgumentNullException(nameof(historyStore));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectoryPath);
        _logDirectoryPath = logDirectoryPath;
        _openSettingsAction = openSettingsAction ?? throw new ArgumentNullException(nameof(openSettingsAction));

        InitializeComponent();

        VersionBadgeText.Text = FormatVersionTag(currentVersion);
        HistoryListBox.ItemsSource = _filteredHistoryItems;
        LogsListBox.ItemsSource = _filteredLogItems;
        LogLevelFilterComboBox.ItemsSource = LogLevelOptions;
        LogLevelFilterComboBox.SelectedIndex = 0;

        _isInitializing = false;

        RefreshHeaderPills(_sessionController.CurrentSettings);
        LoadInitialHistory();
        LoadInitialLogs();
        SubscribeToBackendEvents();
    }

    public event EventHandler? CheckForUpdatesRequested;

    public void HighlightAvailableUpdate(string latestVersion) =>
        MarshalToUi(() =>
        {
            CheckForUpdatesButtonText.Text = $"Update ({FormatVersionTag(latestVersion)})";
            UpdateAvailableDot.Visibility = WpfVisibility.Visible;
            CheckForUpdatesButton.Background = UpdateAvailableBg;
            CheckForUpdatesButton.BorderBrush = UpdateAvailableBorder;
            CheckForUpdatesButton.Foreground = UpdateAvailableFg;
        });

    public void AllowRealClose() => _allowRealClose = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        UnsubscribeFromBackendEvents();
        base.OnClosed(e);
    }

    private void SubscribeToBackendEvents()
    {
        _sessionController.SettingsChanged += OnSessionSettingsChanged;
        _historyStore.EntryRecorded += OnHistoryEntryRecorded;
        _historyStore.HistoryCleared += OnHistoryCleared;
        _logger.EntryLogged += OnLogEntryLogged;
        _logger.LogsCleared += OnLogsCleared;
    }

    private void UnsubscribeFromBackendEvents()
    {
        _sessionController.SettingsChanged -= OnSessionSettingsChanged;
        _historyStore.EntryRecorded -= OnHistoryEntryRecorded;
        _historyStore.HistoryCleared -= OnHistoryCleared;
        _logger.EntryLogged -= OnLogEntryLogged;
        _logger.LogsCleared -= OnLogsCleared;
    }

    private void LoadInitialHistory()
    {
        _allHistoryItems.Clear();
        foreach (PromptHistoryEntry entry in _historyStore.GetEntries())
        {
            _allHistoryItems.Add(new HistoryEntryViewModel(entry));
        }

        RefreshFilteredHistory();
        SelectFirstHistoryItemIfNoneSelected();
    }

    private void LoadInitialLogs()
    {
        _allLogItems.Clear();
        foreach (AppLogEntry entry in _logger.GetEntries())
        {
            _allLogItems.Add(new LogEntryViewModel(entry));
        }

        ApplyLogFilter();
        ScrollLogsToLatest();
    }

    private void RefreshHeaderPills(AppSettings settings)
    {
        PrimaryModelPillText.Text = $"Main: {settings.PrimaryProvider} / {settings.ResolvePrimaryModelName()}";

        if (settings.EnableFallback)
        {
            FallbackModelPillText.Text = $"Fallback: {settings.FallbackProvider} / {settings.ResolveFallbackModelName()}";
            FallbackModelPillText.Foreground = ActiveFallbackTextBrush;
            FallbackPillDot.Fill = ActiveFallbackDotBrush;
            FallbackPillBorder.BorderBrush = ActiveFallbackBorderBrush;
        }
        else
        {
            FallbackModelPillText.Text = "Fallback: Off";
            FallbackModelPillText.Foreground = InactiveFallbackTextBrush;
            FallbackPillDot.Fill = InactiveFallbackDotBrush;
            FallbackPillBorder.BorderBrush = InactiveFallbackBorderBrush;
        }

        ShortcutBadgeText.Text = FormatSpacedShortcut(settings.CaptureHotkey);
    }

    private static string FormatSpacedShortcut(HotkeyBinding binding) =>
        HotkeyKeyCatalog.FormatBinding(binding).Replace("+", " + ", StringComparison.Ordinal);

    private static string FormatVersionTag(string? version)
    {
        string trimmed = (version ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return "v1.0.0";
        }

        return trimmed.StartsWith('v') || trimmed.StartsWith('V') ? trimmed : $"v{trimmed}";
    }

    private void OnSessionSettingsChanged(object? sender, AppSettings settings) =>
        MarshalToUi(() => RefreshHeaderPills(settings));

    private void OnHistoryEntryRecorded(object? sender, PromptHistoryEntry entry) =>
        MarshalToUi(() =>
        {
            var viewModel = new HistoryEntryViewModel(entry);
            _allHistoryItems.Insert(0, viewModel);
            while (_allHistoryItems.Count > IPromptHistoryStore.MaxEntries)
            {
                _allHistoryItems.RemoveAt(_allHistoryItems.Count - 1);
            }

            RefreshFilteredHistory();

            if (_filteredHistoryItems.Count > 0 && ReferenceEquals(_filteredHistoryItems[0], viewModel))
            {
                HistoryListBox.SelectedItem = viewModel;
            }
        });

    private void OnHistoryCleared(object? sender, EventArgs e) =>
        MarshalToUi(() =>
        {
            _allHistoryItems.Clear();
            RefreshFilteredHistory();
        });

    private void OnLogEntryLogged(object? sender, AppLogEntry entry) =>
        MarshalToUi(() =>
        {
            var viewModel = new LogEntryViewModel(entry);
            _allLogItems.Add(viewModel);
            while (_allLogItems.Count > InMemoryAppLogger.DefaultMaxEntries)
            {
                _allLogItems.RemoveAt(0);
            }

            if (viewModel.MatchesFilter(ReadSelectedLogLevelFilter(), LogSearchTextBox.Text))
            {
                _filteredLogItems.Add(viewModel);
                while (_filteredLogItems.Count > InMemoryAppLogger.DefaultMaxEntries)
                {
                    _filteredLogItems.RemoveAt(0);
                }

                UpdateLogsEmptyState();
                ScrollLogsToLatest();
            }
        });

    private void OnLogsCleared(object? sender, EventArgs e) =>
        MarshalToUi(() =>
        {
            _allLogItems.Clear();
            _filteredLogItems.Clear();
            UpdateLogsEmptyState();
        });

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

    private void OnCaptureNowClicked(object sender, WpfRoutedEventArgs e) =>
        _sessionController.TriggerCapture();

    private void OnCheckForUpdatesClicked(object sender, WpfRoutedEventArgs e) =>
        CheckForUpdatesRequested?.Invoke(this, EventArgs.Empty);

    private void OnSettingsClicked(object sender, WpfRoutedEventArgs e) =>
        _openSettingsAction();

    private void OnHistorySearchTextChanged(object sender, WpfTextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        HistorySearchPlaceholder.Visibility = string.IsNullOrEmpty(HistorySearchTextBox.Text)
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;

        RefreshFilteredHistory();
        SelectFirstHistoryItemIfNoneSelected();
    }

    private void OnClearHistoryClicked(object sender, WpfRoutedEventArgs e) =>
        _historyStore.Clear();

    private void OnHistorySelectionChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        UpdateHistoryDetailPane(HistoryListBox.SelectedItem as HistoryEntryViewModel);
    }

    private void OnCopyAnswerClicked(object sender, WpfRoutedEventArgs e)
    {
        if (HistoryListBox.SelectedItem is not HistoryEntryViewModel selected)
        {
            return;
        }

        string defaultLabel = selected.Entry.IsSuccess ? "Copy Answer" : "Copy Error";
        if (TryCopyTextToClipboard(selected.BuildCopyableAnswer()))
        {
            ShowTemporaryButtonLabel(CopyAnswerButton, "Copied!", defaultLabel);
        }
    }

    private void OnCopyFullClicked(object sender, WpfRoutedEventArgs e)
    {
        if (HistoryListBox.SelectedItem is not HistoryEntryViewModel selected)
        {
            return;
        }

        if (TryCopyTextToClipboard(selected.BuildCopyableFullText()))
        {
            ShowTemporaryButtonLabel(CopyFullButton, "Copied!", "Copy Full");
        }
    }

    private void OnShowOnOverlayClicked(object sender, WpfRoutedEventArgs e)
    {
        if (HistoryListBox.SelectedItem is not HistoryEntryViewModel selected)
        {
            return;
        }

        _sessionController.ShowHistoryEntryOnOverlay(selected.Entry);
    }

    private void OnLogLevelFilterChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        ApplyLogFilter();
    }

    private void OnLogSearchTextChanged(object sender, WpfTextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        LogSearchPlaceholder.Visibility = string.IsNullOrEmpty(LogSearchTextBox.Text)
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;

        ApplyLogFilter();
    }

    private void OnCopyLogsClicked(object sender, WpfRoutedEventArgs e)
    {
        if (_filteredLogItems.Count == 0)
        {
            return;
        }

        string formattedLogs = string.Join(
            Environment.NewLine,
            _filteredLogItems.Select(item => FileAppLogger.FormatLine(item.Entry)));

        if (TryCopyTextToClipboard(formattedLogs))
        {
            ShowTemporaryButtonLabel(CopyLogsButton, "Copied!", "Copy Logs");
        }
    }

    private void OnOpenLogFolderClicked(object sender, WpfRoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_logDirectoryPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = _logDirectoryPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            _logger.LogWarning("Logs", $"Could not open log folder: {ex.Message}");
        }
    }

    private void OnClearLogsClicked(object sender, WpfRoutedEventArgs e) =>
        _logger.Clear();

    private void RefreshFilteredHistory()
    {
        Guid? previouslySelectedId = (HistoryListBox.SelectedItem as HistoryEntryViewModel)?.Entry.Id;
        string searchText = HistorySearchTextBox.Text ?? string.Empty;

        _filteredHistoryItems.Clear();
        foreach (HistoryEntryViewModel item in _allHistoryItems)
        {
            if (item.MatchesFilter(searchText))
            {
                _filteredHistoryItems.Add(item);
            }
        }

        UpdateHistoryHeaderAndEmptyState(searchText);

        HistoryEntryViewModel? preservedSelection = previouslySelectedId.HasValue
            ? _filteredHistoryItems.FirstOrDefault(item => item.Entry.Id == previouslySelectedId.Value)
            : null;

        HistoryListBox.SelectedItem = preservedSelection;
        UpdateHistoryDetailPane(preservedSelection);
    }

    private void SelectFirstHistoryItemIfNoneSelected()
    {
        if (HistoryListBox.SelectedItem is null && _filteredHistoryItems.Count > 0)
        {
            HistoryListBox.SelectedItem = _filteredHistoryItems[0];
            UpdateHistoryDetailPane(_filteredHistoryItems[0]);
        }
    }

    private void UpdateHistoryHeaderAndEmptyState(string searchText)
    {
        int totalCount = _allHistoryItems.Count;
        int filteredCount = _filteredHistoryItems.Count;

        HistoryTabItem.Header = $"History ({totalCount}/{IPromptHistoryStore.MaxEntries})";
        HistoryCountText.Text = string.IsNullOrWhiteSpace(searchText)
            ? $"{totalCount} / {IPromptHistoryStore.MaxEntries}"
            : $"{filteredCount} of {totalCount} / {IPromptHistoryStore.MaxEntries}";

        ClearHistoryButton.IsEnabled = totalCount > 0;

        bool isListEmpty = filteredCount == 0;
        HistoryListEmptyState.Visibility = isListEmpty ? WpfVisibility.Visible : WpfVisibility.Collapsed;

        if (isListEmpty)
        {
            bool hasFilter = !string.IsNullOrWhiteSpace(searchText) && totalCount > 0;
            HistoryListEmptyTitle.Text = hasFilter ? "No matching prompts" : "No prompts yet";
            HistoryListEmptySubtitle.Text = hasFilter
                ? "Try a different keyword or clear the search box."
                : "Press your capture hotkey or click Capture Now to solve your first region.";
        }
    }

    private void UpdateHistoryDetailPane(HistoryEntryViewModel? selected)
    {
        if (selected is null)
        {
            DetailContentGrid.Visibility = WpfVisibility.Collapsed;
            DetailEmptyState.Visibility = WpfVisibility.Visible;
            return;
        }

        DetailEmptyState.Visibility = WpfVisibility.Collapsed;
        DetailContentGrid.Visibility = WpfVisibility.Visible;

        PromptHistoryEntry entry = selected.Entry;
        DetailTimestampText.Text = selected.FullTimestamp;
        DetailModelUsedText.Text = selected.ModelBadgeText;
        DetailPrimaryModelText.Text = selected.PrimaryModelText;
        DetailDurationText.Text = selected.DurationLabel;
        DetailDimensionsText.Text = selected.DimensionsLabel;
        DetailFallbackBadge.Visibility = entry.UsedFallback ? WpfVisibility.Visible : WpfVisibility.Collapsed;

        if (entry.IsSuccess)
        {
            DetailStatusBadge.Background = SuccessBadgeBg;
            DetailStatusText.Foreground = SuccessBadgeFg;
            DetailStatusText.Text = "Success";

            DetailSuccessPanel.Visibility = WpfVisibility.Visible;
            DetailErrorPanel.Visibility = WpfVisibility.Collapsed;

            DetailFinalAnswerBox.Text = string.IsNullOrWhiteSpace(entry.FinalAnswer)
                ? "(No final answer returned)"
                : entry.FinalAnswer.Trim();
            DetailExplanationBox.Text = string.IsNullOrWhiteSpace(entry.Explanation)
                ? "(No explanation returned)"
                : entry.Explanation.Trim();
            CopyAnswerButton.Content = "Copy Answer";
        }
        else
        {
            DetailStatusBadge.Background = ErrorBadgeBg;
            DetailStatusText.Foreground = ErrorBadgeFg;
            DetailStatusText.Text = "Error";

            DetailSuccessPanel.Visibility = WpfVisibility.Collapsed;
            DetailErrorPanel.Visibility = WpfVisibility.Visible;

            DetailErrorHeader.Text = entry.ErrorKind == SolverErrorKind.None
                ? "ERROR DETAILS"
                : $"ERROR DETAILS · {entry.ErrorKind}";
            DetailErrorBox.Text = string.IsNullOrWhiteSpace(entry.ErrorMessage)
                ? "An unexpected error occurred."
                : entry.ErrorMessage.Trim();
            CopyAnswerButton.Content = "Copy Error";
        }
    }

    private void ApplyLogFilter()
    {
        AppLogLevel? levelFilter = ReadSelectedLogLevelFilter();
        string searchText = LogSearchTextBox.Text ?? string.Empty;

        _filteredLogItems.Clear();
        foreach (LogEntryViewModel item in _allLogItems)
        {
            if (item.MatchesFilter(levelFilter, searchText))
            {
                _filteredLogItems.Add(item);
            }
        }

        UpdateLogsEmptyState();
        ScrollLogsToLatest();
    }

    private void UpdateLogsEmptyState()
    {
        LogsEmptyState.Visibility = _filteredLogItems.Count == 0
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
        CopyLogsButton.IsEnabled = _filteredLogItems.Count > 0;
        ClearLogsButton.IsEnabled = _allLogItems.Count > 0;
    }

    private void ScrollLogsToLatest()
    {
        if (_filteredLogItems.Count > 0)
        {
            LogsListBox.ScrollIntoView(_filteredLogItems[^1]);
        }
    }

    private AppLogLevel? ReadSelectedLogLevelFilter() =>
        LogLevelFilterComboBox.SelectedItem is LogLevelFilterOption option
            ? option.Level
            : null;

    private bool TryCopyTextToClipboard(string text)
    {
        try
        {
            WpfClipboard.SetText(text ?? string.Empty);
            return true;
        }
        catch (ExternalException ex)
        {
            _logger.LogWarning("Clipboard", $"Failed to copy text to clipboard: {ex.Message}");
            return false;
        }
    }

    private void ShowTemporaryButtonLabel(WpfButton button, string temporaryText, string defaultText)
    {
        button.Content = temporaryText;
        var resetTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(CopyFeedbackDurationMilliseconds),
            DispatcherPriority.Background,
            (sender, _) =>
            {
                if (sender is DispatcherTimer timer)
                {
                    timer.Stop();
                }

                button.Content = defaultText;
            },
            Dispatcher);
        resetTimer.Start();
    }

    private static WpfSolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new WpfSolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
