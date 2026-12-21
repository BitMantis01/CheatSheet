using System.Runtime.InteropServices;
using System.Windows.Interop;
using CheatSheet.Core.Models;
using WpfWindow = System.Windows.Window;

namespace CheatSheet.App.Platform;

public static class ClickThroughWindowHelper
{
    public static void ApplyClickThroughStyles(WpfWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException("Window handle must be initialized before applying click-through styles.");
        }

        IntPtr existingStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        long clickThroughStyle = existingStyle.ToInt64()
            | NativeMethods.WS_EX_TRANSPARENT
            | NativeMethods.WS_EX_NOACTIVATE
            | NativeMethods.WS_EX_TOOLWINDOW;

        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(clickThroughStyle));
    }

    public static void MoveWindowNoActivate(WpfWindow window, int physicalX, int physicalY)
    {
        ArgumentNullException.ThrowIfNull(window);

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        const uint flags = NativeMethods.SWP_NOSIZE
            | NativeMethods.SWP_NOZORDER
            | NativeMethods.SWP_NOACTIVATE;

        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, physicalX, physicalY, 0, 0, flags);
    }

    public static void MoveAndResizeWindow(
        WpfWindow window,
        int physicalX,
        int physicalY,
        int physicalWidth,
        int physicalHeight)
    {
        ArgumentNullException.ThrowIfNull(window);

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        const uint flags = NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE;
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, physicalX, physicalY, physicalWidth, physicalHeight, flags);
    }

    public static OverlaySize GetWindowPhysicalSize(WpfWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT rect))
        {
            return new OverlaySize(0, 0);
        }

        int width = Math.Max(0, rect.Right - rect.Left);
        int height = Math.Max(0, rect.Bottom - rect.Top);
        return new OverlaySize(width, height);
    }

    public static ScreenPoint GetPhysicalCursorPosition()
    {
        return NativeMethods.GetCursorPos(out NativeMethods.POINT point)
            ? new ScreenPoint(point.X, point.Y)
            : new ScreenPoint(0, 0);
    }

    public static ScreenBounds GetMonitorWorkAreaForPoint(ScreenPoint physicalPoint)
    {
        ArgumentNullException.ThrowIfNull(physicalPoint);

        var nativePoint = new NativeMethods.POINT
        {
            X = physicalPoint.X,
            Y = physicalPoint.Y
        };

        IntPtr monitorHandle = NativeMethods.MonitorFromPoint(nativePoint, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var monitorInfo = new NativeMethods.MONITORINFO
        {
            cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>()
        };

        if (monitorHandle != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitorHandle, ref monitorInfo))
        {
            NativeMethods.RECT workArea = monitorInfo.rcWork;
            return new ScreenBounds(
                workArea.Left,
                workArea.Top,
                Math.Max(0, workArea.Right - workArea.Left),
                Math.Max(0, workArea.Bottom - workArea.Top));
        }

        return GetVirtualScreenBounds();
    }

    public static ScreenBounds GetVirtualScreenBounds()
    {
        int left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int width = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        int height = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
        return new ScreenBounds(left, top, width, height);
    }
}
