using System.Runtime.InteropServices;
using System.Windows.Threading;
using CheatSheet.Core.Interfaces;
using WpfClipboard = System.Windows.Clipboard;

namespace CheatSheet.App.Platform;

public sealed class WpfClipboardService : IClipboardService
{
    private const int MaxAttempts = 5;
    private const int RetryDelayMilliseconds = 20;

    private readonly Dispatcher _dispatcher;

    public WpfClipboardService(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        _dispatcher = dispatcher;
    }

    public void SetText(string text)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        string safeText = text ?? string.Empty;

        if (_dispatcher.CheckAccess())
        {
            TrySetTextWithRetry(safeText);
            return;
        }

        _dispatcher.Invoke(() => TrySetTextWithRetry(safeText));
    }

    private static void TrySetTextWithRetry(string text)
    {
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                WpfClipboard.SetText(text);
                return;
            }
            catch (ExternalException) when (attempt < MaxAttempts)
            {
                Thread.Sleep(RetryDelayMilliseconds);
            }
            catch (ExternalException)
            {
                return;
            }
        }
    }
}
