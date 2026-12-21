using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;

namespace CheatSheet.Core.Services;

public sealed class InMemoryAppLogger : IAppLogger
{
    public const int DefaultMaxEntries = 500;

    private readonly object _syncRoot = new();
    private readonly Queue<AppLogEntry> _entries;
    private readonly int _maxEntries;

    public InMemoryAppLogger(int maxEntries = DefaultMaxEntries)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxEntries, 0);

        _maxEntries = maxEntries;
        _entries = new Queue<AppLogEntry>(Math.Min(maxEntries, DefaultMaxEntries));
    }

    public event EventHandler<AppLogEntry>? EntryLogged;
    public event EventHandler? LogsCleared;

    public IReadOnlyList<AppLogEntry> GetEntries()
    {
        lock (_syncRoot)
        {
            return _entries.ToArray();
        }
    }

    public void LogInfo(string category, string message) => Append(AppLogLevel.Info, category, message);

    public void LogWarning(string category, string message) => Append(AppLogLevel.Warning, category, message);

    public void LogError(string category, string message) => Append(AppLogLevel.Error, category, message);

    public void Clear()
    {
        lock (_syncRoot)
        {
            _entries.Clear();
        }

        LogsCleared?.Invoke(this, EventArgs.Empty);
    }

    private void Append(AppLogLevel level, string category, string message)
    {
        AppLogEntry entry = new(
            Timestamp: DateTimeOffset.UtcNow,
            Level: level,
            Category: string.IsNullOrWhiteSpace(category) ? "General" : category.Trim(),
            Message: message ?? string.Empty);

        lock (_syncRoot)
        {
            while (_entries.Count >= _maxEntries)
            {
                _entries.Dequeue();
            }

            _entries.Enqueue(entry);
        }

        EntryLogged?.Invoke(this, entry);
    }
}
