using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using WpfBrush = System.Windows.Media.Brush;
using WpfButton = System.Windows.Controls.Button;
using WpfClipboard = System.Windows.Clipboard;
using WpfColor = System.Windows.Media.Color;
using WpfRoutedEventArgs = System.Windows.RoutedEventArgs;
using WpfSelectionChangedEventArgs = System.Windows.Controls.SelectionChangedEventArgs;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfTextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;
using WpfUserControl = System.Windows.Controls.UserControl;
using WpfVisibility = System.Windows.Visibility;

namespace CheatSheet.App.UI.Views;

public partial class HistoryView : WpfUserControl
{
    private const int CopyFeedbackDurationMilliseconds = 1400;

    private static readonly WpfBrush SuccessBrush = CreateFrozenBrush(0x34, 0xD3, 0x99);
    private static readonly WpfBrush ErrorBrush = CreateFrozenBrush(0xF8, 0x71, 0x71);

    private readonly List<HistoryEntryViewModel> _allItems = [];
    private readonly ObservableCollection<HistoryEntryViewModel> _filteredItems = [];

    private IPromptHistoryStore? _historyStore;
    private IAppLogger? _logger;
    private Action<PromptHistoryEntry>? _showOnOverlayAction;
    private bool _isInitializing = true;

    public HistoryView()
    {
        InitializeComponent();
        HistoryListBox.ItemsSource = _filteredItems;
        _isInitializing = false;
    }

    public event EventHandler<int>? EntryCountChanged;

    public void Initialize(
        IPromptHistoryStore historyStore,
        IAppLogger logger,
        Action<PromptHistoryEntry> showOnOverlayAction)
    {
        Detach();

        _historyStore = historyStore ?? throw new ArgumentNullException(nameof(historyStore));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _showOnOverlayAction = showOnOverlayAction ?? throw new ArgumentNullException(nameof(showOnOverlayAction));

        LoadInitialEntries();
        _historyStore.EntryRecorded += OnEntryRecorded;
        _historyStore.HistoryCleared += OnHistoryCleared;
    }

    public void Detach()
    {
        if (_historyStore is not null)
        {
            _historyStore.EntryRecorded -= OnEntryRecorded;
            _historyStore.HistoryCleared -= OnHistoryCleared;
            _historyStore = null;
        }
    }

    private void LoadInitialEntries()
    {
        _allItems.Clear();
        if (_historyStore is not null)
        {
            foreach (PromptHistoryEntry entry in _historyStore.GetEntries())
            {
                _allItems.Add(new HistoryEntryViewModel(entry));
            }
        }

        RefreshFilteredList();
        SelectFirstIfNoneSelected();
    }

    private void OnEntryRecorded(object? sender, PromptHistoryEntry entry) =>
        MarshalToUi(() =>
        {
            var viewModel = new HistoryEntryViewModel(entry);
            _allItems.Insert(0, viewModel);
            while (_allItems.Count > IPromptHistoryStore.MaxEntries)
            {
                _allItems.RemoveAt(_allItems.Count - 1);
            }

            RefreshFilteredList();

            if (_filteredItems.Count > 0 && ReferenceEquals(_filteredItems[0], viewModel))
            {
                HistoryListBox.SelectedItem = viewModel;
            }
        });

    private void OnHistoryCleared(object? sender, EventArgs e) =>
        MarshalToUi(() =>
        {
            _allItems.Clear();
            RefreshFilteredList();
        });

    private void OnSearchTextChanged(object sender, WpfTextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchTextBox.Text)
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;

        RefreshFilteredList();
        SelectFirstIfNoneSelected();
    }

    private void OnClearClicked(object sender, WpfRoutedEventArgs e) =>
        _historyStore?.Clear();

    private void OnHistorySelectionChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        UpdateDetailPane(HistoryListBox.SelectedItem as HistoryEntryViewModel);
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
            ShowTemporaryButtonLabel(CopyAnswerButton, "Copied", defaultLabel);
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
            ShowTemporaryButtonLabel(CopyFullButton, "Copied", "Copy Full");
        }
    }

    private void OnShowOnOverlayClicked(object sender, WpfRoutedEventArgs e)
    {
        if (HistoryListBox.SelectedItem is not HistoryEntryViewModel selected)
        {
            return;
        }

        _showOnOverlayAction?.Invoke(selected.Entry);
    }

    private void RefreshFilteredList()
    {
        Guid? previouslySelectedId = (HistoryListBox.SelectedItem as HistoryEntryViewModel)?.Entry.Id;
        string searchText = SearchTextBox.Text ?? string.Empty;

        _filteredItems.Clear();
        foreach (HistoryEntryViewModel item in _allItems)
        {
            if (item.MatchesFilter(searchText))
            {
                _filteredItems.Add(item);
            }
        }

        UpdateHeaderAndEmptyState(searchText);

        HistoryEntryViewModel? preserved = previouslySelectedId.HasValue
            ? _filteredItems.FirstOrDefault(item => item.Entry.Id == previouslySelectedId.Value)
            : null;

        HistoryListBox.SelectedItem = preserved;
        UpdateDetailPane(preserved);
        EntryCountChanged?.Invoke(this, _allItems.Count);
    }

    private void SelectFirstIfNoneSelected()
    {
        if (HistoryListBox.SelectedItem is null && _filteredItems.Count > 0)
        {
            HistoryListBox.SelectedItem = _filteredItems[0];
            UpdateDetailPane(_filteredItems[0]);
        }
    }

    private void UpdateHeaderAndEmptyState(string searchText)
    {
        int totalCount = _allItems.Count;
        int filteredCount = _filteredItems.Count;

        HistoryCountText.Text = string.IsNullOrWhiteSpace(searchText)
            ? $"{totalCount} of {IPromptHistoryStore.MaxEntries}"
            : $"{filteredCount} / {totalCount}";

        ClearButton.IsEnabled = totalCount > 0;

        bool isEmpty = filteredCount == 0;
        ListEmptyState.Visibility = isEmpty ? WpfVisibility.Visible : WpfVisibility.Collapsed;

        if (isEmpty)
        {
            bool isFiltered = !string.IsNullOrWhiteSpace(searchText) && totalCount > 0;
            ListEmptyTitle.Text = isFiltered ? "No matches" : "No captures yet";
            ListEmptySubtitle.Text = isFiltered
                ? "Try a different search term."
                : "Press your capture hotkey or click Capture in the sidebar to begin.";
        }
    }

    private void UpdateDetailPane(HistoryEntryViewModel? selected)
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
        DetailModeText.Text = selected.ModeName;
        DetailDurationText.Text = selected.DurationLabel;
        DetailDimensionsText.Text = selected.DimensionsLabel;
        DetailFallbackText.Visibility = entry.UsedFallback ? WpfVisibility.Visible : WpfVisibility.Collapsed;

        DetailPrimaryHeadingText.Text = selected.PrimaryHeading;
        DetailSecondaryHeadingText.Text = selected.SecondaryHeading;

        if (entry.IsSuccess)
        {
            DetailStatusDot.Fill = SuccessBrush;
            DetailStatusText.Foreground = SuccessBrush;
            DetailStatusText.Text = "Solved";

            DetailSuccessPanel.Visibility = WpfVisibility.Visible;
            DetailErrorPanel.Visibility = WpfVisibility.Collapsed;

            DetailFinalAnswerBox.Text = string.IsNullOrWhiteSpace(entry.FinalAnswer)
                ? "(No final answer returned)"
                : entry.FinalAnswer.Trim();
            DetailExplanationBox.Text = string.IsNullOrWhiteSpace(entry.Explanation)
                ? "No explanation provided."
                : entry.Explanation.Trim();
            CopyAnswerButton.Content = "Copy Answer";
        }
        else
        {
            DetailStatusDot.Fill = ErrorBrush;
            DetailStatusText.Foreground = ErrorBrush;
            DetailStatusText.Text = "Failed";

            DetailSuccessPanel.Visibility = WpfVisibility.Collapsed;
            DetailErrorPanel.Visibility = WpfVisibility.Visible;

            DetailErrorHeader.Text = entry.ErrorKind == SolverErrorKind.None
                ? "ERROR DETAILS"
                : $"ERROR DETAILS · {entry.ErrorKind.ToString().ToUpperInvariant()}";
            DetailErrorBox.Text = string.IsNullOrWhiteSpace(entry.ErrorMessage)
                ? "An unexpected error occurred."
                : entry.ErrorMessage.Trim();
            CopyAnswerButton.Content = "Copy Error";
        }
    }

    private bool TryCopyTextToClipboard(string text)
    {
        try
        {
            WpfClipboard.SetText(text ?? string.Empty);
            return true;
        }
        catch (ExternalException ex)
        {
            _logger?.LogWarning("Clipboard", $"Failed to copy text to clipboard: {ex.Message}");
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
}
