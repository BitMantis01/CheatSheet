using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;

namespace CheatSheet.App.Platform;

public sealed class Win32HotkeyManager : IHotkeyManager
{
    private const int CaptureHotkeyId = 1;
    private const int DismissHotkeyId = 2;

    private readonly Dispatcher _dispatcher;
    private readonly HwndSource _messageWindow;
    private readonly NativeMethods.LowLevelKeyboardProc _escapeHookProc;

    private bool _isCaptureRegistered;
    private bool _isDismissRegistered;
    private IntPtr _escapeHookHandle;
    private bool _disposed;

    public Win32HotkeyManager(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);

        _dispatcher = dispatcher;
        _escapeHookProc = HandleLowLevelKeyboardEvent;
        _messageWindow = InvokeOnDispatcher(CreateMessageWindow);
    }

    public event EventHandler? CaptureRequested;
    public event EventHandler? DismissRequested;

    public bool TryRegisterCaptureHotkey(HotkeyBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);

        if (_disposed || !binding.IsValid)
        {
            return false;
        }

        return InvokeOnDispatcher(() => RegisterHotkeyOnUiThread(CaptureHotkeyId, binding, ref _isCaptureRegistered));
    }

    public bool TryRegisterDismissHotkey(HotkeyBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);

        if (_disposed || !binding.IsValid)
        {
            return false;
        }

        return InvokeOnDispatcher(() => RegisterHotkeyOnUiThread(DismissHotkeyId, binding, ref _isDismissRegistered));
    }

    public void UnregisterAll()
    {
        if (_disposed)
        {
            return;
        }

        RunOnDispatcherIfAvailable(UnregisterAllOnUiThread);
    }

    public void EnableEscapeDismiss()
    {
        if (_disposed)
        {
            return;
        }

        RunOnDispatcherIfAvailable(InstallEscapeHookOnUiThread);
    }

    public void DisableEscapeDismiss()
    {
        if (_dispatcher.CheckAccess() || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            UninstallEscapeHook();
            return;
        }

        _dispatcher.Invoke(UninstallEscapeHook);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UninstallEscapeHook();
        RunOnDispatcherIfAvailable(DisposeMessageWindowOnUiThread);
    }

    private HwndSource CreateMessageWindow()
    {
        var parameters = new HwndSourceParameters("CheatSheetHotkeyMessageWindow")
        {
            ParentWindow = NativeMethods.HWND_MESSAGE,
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };

        var source = new HwndSource(parameters);
        source.AddHook(HandleWindowMessage);
        return source;
    }

    private bool RegisterHotkeyOnUiThread(int hotkeyId, HotkeyBinding binding, ref bool isRegistered)
    {
        IntPtr hwnd = _messageWindow.Handle;
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        if (isRegistered)
        {
            NativeMethods.UnregisterHotKey(hwnd, hotkeyId);
            isRegistered = false;
        }

        uint modifiers = ToWin32Modifiers(binding.Modifiers) | NativeMethods.MOD_NOREPEAT;
        bool succeeded = NativeMethods.RegisterHotKey(hwnd, hotkeyId, modifiers, (uint)binding.VirtualKey);
        isRegistered = succeeded;
        return succeeded;
    }

    private void UnregisterAllOnUiThread()
    {
        IntPtr hwnd = _messageWindow.Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        if (_isCaptureRegistered)
        {
            NativeMethods.UnregisterHotKey(hwnd, CaptureHotkeyId);
            _isCaptureRegistered = false;
        }

        if (_isDismissRegistered)
        {
            NativeMethods.UnregisterHotKey(hwnd, DismissHotkeyId);
            _isDismissRegistered = false;
        }
    }

    private void InstallEscapeHookOnUiThread()
    {
        if (_disposed || _escapeHookHandle != IntPtr.Zero)
        {
            return;
        }

        IntPtr moduleHandle = NativeMethods.GetModuleHandle(null);
        _escapeHookHandle = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL,
            _escapeHookProc,
            moduleHandle,
            0);
    }

    private void UninstallEscapeHook()
    {
        IntPtr hookHandle = Interlocked.Exchange(ref _escapeHookHandle, IntPtr.Zero);
        if (hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(hookHandle);
        }
    }

    private void DisposeMessageWindowOnUiThread()
    {
        UnregisterAllOnUiThread();
        _messageWindow.RemoveHook(HandleWindowMessage);
        _messageWindow.Dispose();
    }

    private IntPtr HandleWindowMessage(
        IntPtr hwnd,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (message != NativeMethods.WM_HOTKEY)
        {
            return IntPtr.Zero;
        }

        int hotkeyId = wParam.ToInt32();
        if (hotkeyId == CaptureHotkeyId)
        {
            handled = true;
            _dispatcher.BeginInvoke(() => CaptureRequested?.Invoke(this, EventArgs.Empty));
        }
        else if (hotkeyId == DismissHotkeyId)
        {
            handled = true;
            _dispatcher.BeginInvoke(() => DismissRequested?.Invoke(this, EventArgs.Empty));
        }

        return IntPtr.Zero;
    }

    private IntPtr HandleLowLevelKeyboardEvent(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && IsKeyDownMessage(wParam))
        {
            var keyboardData = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            if (keyboardData.vkCode == NativeMethods.VK_ESCAPE)
            {
                _dispatcher.BeginInvoke(() => DismissRequested?.Invoke(this, EventArgs.Empty));
                return new IntPtr(1);
            }
        }

        return NativeMethods.CallNextHookEx(_escapeHookHandle, nCode, wParam, lParam);
    }

    private static bool IsKeyDownMessage(IntPtr wParam)
    {
        long message = wParam.ToInt64();
        return message == NativeMethods.WM_KEYDOWN || message == NativeMethods.WM_SYSKEYDOWN;
    }

    private static uint ToWin32Modifiers(KeyModifiers modifiers)
    {
        uint nativeModifiers = 0;

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            nativeModifiers |= NativeMethods.MOD_ALT;
        }

        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            nativeModifiers |= NativeMethods.MOD_CONTROL;
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            nativeModifiers |= NativeMethods.MOD_SHIFT;
        }

        if (modifiers.HasFlag(KeyModifiers.Windows))
        {
            nativeModifiers |= NativeMethods.MOD_WIN;
        }

        return nativeModifiers;
    }

    private T InvokeOnDispatcher<T>(Func<T> action)
    {
        if (_dispatcher.CheckAccess())
        {
            return action();
        }

        return _dispatcher.Invoke(action);
    }

    private void RunOnDispatcherIfAvailable(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
        {
            _dispatcher.Invoke(action);
        }
    }
}
