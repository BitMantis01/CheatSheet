using CheatSheet.Core.Models;

namespace CheatSheet.Core.Interfaces;

public interface IHotkeyManager : IDisposable
{
    event EventHandler? CaptureRequested;
    event EventHandler? DismissRequested;
    event EventHandler? CopyAnswerRequested;
    event EventHandler? ToggleExplanationRequested;
    event EventHandler? TogglePinRequested;

    bool TryRegisterCaptureHotkey(HotkeyBinding binding);
    bool TryRegisterDismissHotkey(HotkeyBinding binding);
    void UnregisterAll();

    void EnableEscapeDismiss();
    void DisableEscapeDismiss();

    void EnableOverlayActionHotkeys();
    void DisableOverlayActionHotkeys();
}
