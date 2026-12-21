namespace CheatSheet.Core.Models;

public sealed record HotkeyBinding(KeyModifiers Modifiers, int VirtualKey)
{
    private const int VirtualKeyC = 0x43;
    private const int VirtualKeyX = 0x58;

    public static HotkeyBinding DefaultCapture { get; } =
        new(KeyModifiers.Control | KeyModifiers.Alt, VirtualKeyC);

    public static HotkeyBinding DefaultDismiss { get; } =
        new(KeyModifiers.Control | KeyModifiers.Alt, VirtualKeyX);

    public bool IsValid => VirtualKey > 0;
}
