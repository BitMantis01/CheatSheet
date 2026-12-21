using CheatSheet.Core.Models;

namespace CheatSheet.Core.Interfaces;

public interface IHotkeyManager : IDisposable
{
    event EventHandler? CaptureRequested;
    event EventHandler? DismissRequested;

    bool TryRegisterCaptureHotkey(HotkeyBinding binding);
    bool TryRegisterDismissHotkey(HotkeyBinding binding);
    void UnregisterAll();

    void EnableEscapeDismiss();
    void DisableEscapeDismiss();
}
