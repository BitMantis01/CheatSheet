using CheatSheet.Core.Models;

namespace CheatSheet.Core.Interfaces;

public interface IOverlayPresenter
{
    event EventHandler<ScreenRegion>? RegionSelected;
    event EventHandler? SelectionCancelled;

    void ShowSelectionOverlay();
    void HideSelectionOverlay();

    void ShowThinking(AppSettings settings, string activeModelLabel = "");
    void UpdateThinkingModel(string activeModelLabel);
    void ShowResult(SolverResult result, AppSettings settings);
    void HideAnswerOverlay();

    void ToggleExplanationVisibility();
    void TogglePinPosition();
    void ShowCopiedFeedback();

    void ApplySettings(AppSettings settings);
}
