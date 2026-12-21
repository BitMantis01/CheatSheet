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
using WpfButton = System.Windows.Controls.Button;
using WpfClipboard = System.Windows.Clipboard;
using WpfRoutedEventArgs = System.Windows.RoutedEventArgs;
using WpfTextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;
using WpfUserControl = System.Windows.Controls.UserControl;
using WpfVisibility = System.Windows.Visibility;

namespace CheatSheet.App.UI.Views;

public partial class LogsView : WpfUserControl
{
    private const int CopyFeedbackDurationMilliseconds = 1400;

    private readonly List<LogEntryViewModel> _allItems = [];
    private readonly ObservableCollection<LogEntryViewModel> _filteredItems = [];

    private IAppLogger? _logger;
    private string _logDirectoryPath = string.Empty;
    private bool _isInitializing = true;

    public LogsView()
    {
        InitializeComponent();
        LogsListBox.ItemsSource = _filteredItems;
        _isInitializing = false;
    }

    public void Initialize(IAppLogger logger, string logDirectoryPath)
    {
        Detach();

        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectoryPath);
        _logDirectoryPath = logDirectoryPath;

        LoadInitialEntries();
        _logger.EntryLogged += OnEntryLogged;
        _logger.LogsCleared += OnLogsCleared;
    }

    public void Detach()
    {
        if (_logger is not null)
        {
            _logger.EntryLogged -= OnEntryLogged;
            _logger.LogsCleared -= OnLogsCleared;
            _logger = null;
        }
    }

    private void LoadInitialEntries()
    {
        _allItems.Clear();
        if (_logger is not null)
        {
            foreach (AppLogEntry entry in _logger.GetEntries())
            {
                _allItems.Add(new LogEntryViewModel(entry));
            }
        }

        ApplyFilter();
    }

    private void OnEntryLogged(object? sender, AppLogEntry entry) =>
        MarshalToUi(() =>
        {
            var viewModel = new LogEntryViewModel(entry);
            _allItems.Add(viewModel);
            while (_allItems.Count > InMemoryAppLogger.DefaultMaxEntries)
            {
                _allItems.RemoveAt(0);
            }

            if (viewModel.MatchesFilter(ReadSelectedLevelFilter(), SearchTextBox.Text))
            {
                _filteredItems.Add(viewModel);
                while (_filteredItems.Count > InMemoryAppLogger.DefaultMaxEntries)
                {
                    _filteredItems.RemoveAt(0);
                }

                UpdateEmptyState();
                ScrollToLatest();
            }
        });

    private void OnLogsCleared(object? sender, EventArgs e) =>
        MarshalToUi(() =>
        {
            _allItems.Clear();
            _filteredItems.Clear();
            UpdateEmptyState();
        });

    private void OnLevelFilterChecked(object sender, WpfRoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        ApplyFilter();
    }

    private void OnSearchTextChanged(object sender, WpfTextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchTextBox.Text)
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;

        ApplyFilter();
    }

    private void OnOpenFolderClicked(object sender, WpfRoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_logDirectoryPath))
        {
            return;
        }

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
            _logger?.LogWarning("Logs", $"Could not open log folder: {ex.Message}");
        }
    }

    private void OnCopyClicked(object sender, WpfRoutedEventArgs e)
    {
        if (_filteredItems.Count == 0)
        {
            return;
        }

        string formattedLogs = string.Join(
            Environment.NewLine,
            _filteredItems.Select(item => FileAppLogger.FormatLine(item.Entry)));

        if (TryCopyTextToClipboard(formattedLogs))
        {
            ShowTemporaryButtonLabel(CopyButton, "Copied", "Copy");
        }
    }

    private void OnClearClicked(object sender, WpfRoutedEventArgs e) =>
        _logger?.Clear();

    private void ApplyFilter()
    {
        AppLogLevel? levelFilter = ReadSelectedLevelFilter();
        string searchText = SearchTextBox.Text ?? string.Empty;

        _filteredItems.Clear();
        foreach (LogEntryViewModel item in _allItems)
        {
            if (item.MatchesFilter(levelFilter, searchText))
            {
                _filteredItems.Add(item);
            }
        }

        UpdateEmptyState();
        ScrollToLatest();
    }

    private void UpdateEmptyState()
    {
        EmptyState.Visibility = _filteredItems.Count == 0
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
        CopyButton.IsEnabled = _filteredItems.Count > 0;
        ClearButton.IsEnabled = _allItems.Count > 0;
    }

    private void ScrollToLatest()
    {
        if (_filteredItems.Count > 0)
        {
            LogsListBox.ScrollIntoView(_filteredItems[^1]);
        }
    }

    private AppLogLevel? ReadSelectedLevelFilter()
    {
        if (FilterInfoRadio.IsChecked == true) return AppLogLevel.Info;
        if (FilterWarnRadio.IsChecked == true) return AppLogLevel.Warning;
        if (FilterErrorRadio.IsChecked == true) return AppLogLevel.Error;
        return null;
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
}
