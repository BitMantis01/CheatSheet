using CheatSheet.Core.Models;

namespace CheatSheet.Core.Interfaces;

public interface IPromptHistoryStore
{
    const int MaxEntries = 20;

    event EventHandler<PromptHistoryEntry>? EntryRecorded;
    event EventHandler? HistoryCleared;

    IReadOnlyList<PromptHistoryEntry> GetEntries();
    void Record(PromptHistoryEntry entry);
    void Clear();
}
