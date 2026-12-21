using System.Windows.Interop;
using WpfWindow = System.Windows.Window;

namespace CheatSheet.App.Platform;

public static class DarkTitleBarHelper
{
    private const int BorderColorBgr = 0x0030241E; // #1E2430 (BorderRailColor)
    private const int CaptionColorBgr = 0x0016110E; // #0E1116 (BgCanvasColor)

    public static void Apply(WpfWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (!TrySetIntAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, 1))
        {
            TrySetIntAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, 1);
        }

        // Unsupported on Windows 10; DWM returns a failing HRESULT that we intentionally ignore.
        TrySetIntAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, NativeMethods.DWMWCP_ROUND);
        TrySetIntAttribute(hwnd, NativeMethods.DWMWA_BORDER_COLOR, BorderColorBgr);
        TrySetIntAttribute(hwnd, NativeMethods.DWMWA_CAPTION_COLOR, CaptionColorBgr);
    }

    private static bool TrySetIntAttribute(IntPtr hwnd, int attribute, int value) =>
        NativeMethods.DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int)) == 0;
}
