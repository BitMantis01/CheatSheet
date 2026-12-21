using System.Windows.Threading;
using CheatSheet.Core.Models;

namespace CheatSheet.App.Platform;

public sealed class CursorTracker : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(16);

    private readonly DispatcherTimer _timer;
    private ScreenPoint? _lastCursorPosition;
    private bool _disposed;

    public CursorTracker(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);

        _timer = new DispatcherTimer(DispatcherPriority.Render, dispatcher)
        {
            Interval = PollInterval
        };
        _timer.Tick += OnTimerTick;
    }

    public event EventHandler<CursorMovedEventArgs>? CursorMoved;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _lastCursorPosition = null;
        PublishIfCursorMoved();

        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    public void Stop()
    {
        if (_timer.IsEnabled)
        {
            _timer.Stop();
        }

        _lastCursorPosition = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
        _timer.Tick -= OnTimerTick;
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        PublishIfCursorMoved();
    }

    private void PublishIfCursorMoved()
    {
        ScreenPoint currentPosition = ClickThroughWindowHelper.GetPhysicalCursorPosition();
        if (currentPosition == _lastCursorPosition)
        {
            return;
        }

        _lastCursorPosition = currentPosition;
        ScreenBounds monitorWorkArea = ClickThroughWindowHelper.GetMonitorWorkAreaForPoint(currentPosition);
        CursorMoved?.Invoke(this, new CursorMovedEventArgs(currentPosition, monitorWorkArea));
    }
}
