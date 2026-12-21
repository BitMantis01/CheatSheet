using System.Windows.Threading;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;

namespace CheatSheet.App.UI;

public sealed class OverlayPresenter : IOverlayPresenter, IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly SelectionOverlayWindow _selectionWindow;
    private readonly AnswerOverlayWindow _answerWindow;
    private AppSettings _latestSettings = new();
    private bool _isDisposed;

    public OverlayPresenter(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

        if (_dispatcher.CheckAccess())
        {
            _selectionWindow = new SelectionOverlayWindow();
            _answerWindow = new AnswerOverlayWindow();
        }
        else
        {
            (_selectionWindow, _answerWindow) = _dispatcher.Invoke(() =>
                (new SelectionOverlayWindow(), new AnswerOverlayWindow()));
        }

        _selectionWindow.RegionSelected += OnSelectionWindowRegionSelected;
        _selectionWindow.SelectionCancelled += OnSelectionWindowCancelled;
    }

    public event EventHandler<ScreenRegion>? RegionSelected;
    public event EventHandler? SelectionCancelled;

    public void ShowSelectionOverlay() =>
        RunOnUiThread(() =>
        {
            _selectionWindow.ApplySettings(_latestSettings);
            _selectionWindow.BeginSelection();
        });

    public void HideSelectionOverlay() =>
        RunOnUiThread(() => _selectionWindow.HideSelection());

    public void ShowThinking(AppSettings settings, string activeModelLabel = "") =>
        RunOnUiThread(() => _answerWindow.ShowThinking(settings, activeModelLabel));

    public void UpdateThinkingModel(string activeModelLabel) =>
        RunOnUiThread(() => _answerWindow.UpdateThinkingModel(activeModelLabel));

    public void ShowResult(SolverResult result, AppSettings settings) =>
        RunOnUiThread(() => _answerWindow.ShowResult(result, settings));

    public void HideAnswerOverlay() =>
        RunOnUiThread(() => _answerWindow.HideOverlay());

    public void ToggleExplanationVisibility() =>
        RunOnUiThread(() => _answerWindow.ToggleExplanationVisibility());

    public void TogglePinPosition() =>
        RunOnUiThread(() => _answerWindow.TogglePinPosition());

    public void ShowCopiedFeedback() =>
        RunOnUiThread(() => _answerWindow.ShowCopiedFeedback());

    public void ApplySettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        RunOnUiThread(() =>
        {
            _latestSettings = settings;
            _answerWindow.ApplySettings(settings);
            _selectionWindow.ApplySettings(settings);
        });
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _selectionWindow.RegionSelected -= OnSelectionWindowRegionSelected;
        _selectionWindow.SelectionCancelled -= OnSelectionWindowCancelled;

        if (_dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            CloseWindows();
        }
        else
        {
            _dispatcher.Invoke(CloseWindows);
        }
    }

    private void CloseWindows()
    {
        _selectionWindow.HideSelection();
        _selectionWindow.Close();
        _answerWindow.Dispose();
    }

    private void RunOnUiThread(Action action)
    {
        if (_isDisposed || _dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.Invoke(action);
        }
    }

    private void OnSelectionWindowRegionSelected(object? sender, ScreenRegion region) =>
        RegionSelected?.Invoke(this, region);

    private void OnSelectionWindowCancelled(object? sender, EventArgs e) =>
        SelectionCancelled?.Invoke(this, EventArgs.Empty);
}
