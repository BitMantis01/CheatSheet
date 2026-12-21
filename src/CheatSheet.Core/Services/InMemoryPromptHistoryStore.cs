using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;

namespace CheatSheet.Core.Services;

public sealed class InMemoryPromptHistoryStore : IPromptHistoryStore
{
    private readonly object _syncRoot = new();
    private readonly LinkedList<PromptHistoryEntry> _entries = new();
    private readonly int _maxEntries;

    public InMemoryPromptHistoryStore(int maxEntries = IPromptHistoryStore.MaxEntries)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxEntries, 0);

        _maxEntries = maxEntries;
    }

    public event EventHandler<PromptHistoryEntry>? EntryRecorded;
    public event EventHandler? HistoryCleared;

    public IReadOnlyList<PromptHistoryEntry> GetEntries()
    {
        lock (_syncRoot)
        {
            return _entries.ToArray();
        }
    }

    public void Record(PromptHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        lock (_syncRoot)
        {
            _entries.AddFirst(entry);
            while (_entries.Count > _maxEntries)
            {
                _entries.RemoveLast();
            }
        }

        EntryRecorded?.Invoke(this, entry);
    }

    public void Clear()
    {
        lock (_syncRoot)
        {
            _entries.Clear();
        }

        HistoryCleared?.Invoke(this, EventArgs.Empty);
    }
}
