using CheatSheet.Core.Models;

namespace CheatSheet.App.UI;

public sealed record HotkeyKeyOption(string DisplayName, int VirtualKey)
{
    public override string ToString() => DisplayName;
}

public static class HotkeyKeyCatalog
{
    private const int VirtualKeyA = 0x41;
    private const int VirtualKeyZ = 0x5A;
    private const int VirtualKeyF1 = 0x70;
    private const int VirtualKeyF12 = 0x7B;

    public static IReadOnlyList<HotkeyKeyOption> SupportedKeys { get; } = BuildSupportedKeys();

    public static HotkeyKeyOption FindOrDefault(int virtualKey)
    {
        foreach (HotkeyKeyOption option in SupportedKeys)
        {
            if (option.VirtualKey == virtualKey)
            {
                return option;
            }
        }

        return SupportedKeys[0];
    }

    public static string FormatBinding(HotkeyBinding binding)
    {
        var parts = new List<string>(capacity: 4);

        if (binding.Modifiers.HasFlag(KeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (binding.Modifiers.HasFlag(KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (binding.Modifiers.HasFlag(KeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (binding.Modifiers.HasFlag(KeyModifiers.Windows))
        {
            parts.Add("Win");
        }

        parts.Add(FormatVirtualKey(binding.VirtualKey));
        return string.Join("+", parts);
    }

    private static string FormatVirtualKey(int virtualKey)
    {
        foreach (HotkeyKeyOption option in SupportedKeys)
        {
            if (option.VirtualKey == virtualKey)
            {
                return option.DisplayName;
            }
        }

        return $"Key(0x{virtualKey:X2})";
    }

    private static IReadOnlyList<HotkeyKeyOption> BuildSupportedKeys()
    {
        var keys = new List<HotkeyKeyOption>();

        for (int vk = VirtualKeyA; vk <= VirtualKeyZ; vk++)
        {
            keys.Add(new HotkeyKeyOption(((char)vk).ToString(), vk));
        }

        for (int vk = VirtualKeyF1; vk <= VirtualKeyF12; vk++)
        {
            int functionNumber = vk - VirtualKeyF1 + 1;
            keys.Add(new HotkeyKeyOption($"F{functionNumber}", vk));
        }

        return keys;
    }
}
