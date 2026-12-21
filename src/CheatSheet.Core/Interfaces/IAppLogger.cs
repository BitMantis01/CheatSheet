using CheatSheet.Core.Models;

namespace CheatSheet.Core.Interfaces;

public interface IAppLogger
{
    event EventHandler<AppLogEntry>? EntryLogged;
    event EventHandler? LogsCleared;

    IReadOnlyList<AppLogEntry> GetEntries();
    void LogInfo(string category, string message);
    void LogWarning(string category, string message);
    void LogError(string category, string message);
    void Clear();
}
