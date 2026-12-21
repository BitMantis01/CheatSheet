using System.IO;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;

namespace CheatSheet.App.Storage;

public sealed class FileAppLogger : IAppLogger
{
    private const long MaxLogFileBytes = 1024 * 1024;

    private readonly InMemoryAppLogger _inMemoryLogger;
    private readonly object _fileLock = new();
    private readonly string _logFilePath;

    public FileAppLogger()
        : this(GetDefaultLogFilePath(), InMemoryAppLogger.DefaultMaxEntries)
    {
    }

    public FileAppLogger(string logFilePath, int maxInMemoryEntries = InMemoryAppLogger.DefaultMaxEntries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logFilePath);

        _logFilePath = logFilePath;
        LogDirectoryPath = Path.GetDirectoryName(logFilePath)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CheatSheet");

        _inMemoryLogger = new InMemoryAppLogger(maxInMemoryEntries);
        _inMemoryLogger.EntryLogged += OnInMemoryEntryLogged;
        _inMemoryLogger.LogsCleared += OnInMemoryLogsCleared;
    }

    public event EventHandler<AppLogEntry>? EntryLogged;
    public event EventHandler? LogsCleared;

    public string LogDirectoryPath { get; }

    public IReadOnlyList<AppLogEntry> GetEntries() => _inMemoryLogger.GetEntries();

    public void LogInfo(string category, string message) => _inMemoryLogger.LogInfo(category, message);

    public void LogWarning(string category, string message) => _inMemoryLogger.LogWarning(category, message);

    public void LogError(string category, string message) => _inMemoryLogger.LogError(category, message);

    public void Clear() => _inMemoryLogger.Clear();

    public static string FormatLine(AppLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        string timestamp = entry.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        string level = FormatLevelTag(entry.Level);
        string message = NormalizeSingleLine(entry.Message);
        return $"[{timestamp}] [{level}] [{entry.Category}] {message}";
    }

    private void OnInMemoryEntryLogged(object? sender, AppLogEntry entry)
    {
        TryAppendToDisk(entry);
        EntryLogged?.Invoke(this, entry);
    }

    private void OnInMemoryLogsCleared(object? sender, EventArgs e) =>
        LogsCleared?.Invoke(this, EventArgs.Empty);

    private void TryAppendToDisk(AppLogEntry entry)
    {
        string line = FormatLine(entry) + Environment.NewLine;

        lock (_fileLock)
        {
            try
            {
                if (!string.IsNullOrEmpty(LogDirectoryPath))
                {
                    Directory.CreateDirectory(LogDirectoryPath);
                }

                if (File.Exists(_logFilePath) && new FileInfo(_logFilePath).Length > MaxLogFileBytes)
                {
                    File.WriteAllText(_logFilePath, line);
                    return;
                }

                File.AppendAllText(_logFilePath, line);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (ArgumentException)
            {
            }
        }
    }

    private static string FormatLevelTag(AppLogLevel level) =>
        level switch
        {
            AppLogLevel.Info => "INFO",
            AppLogLevel.Warning => "WARN",
            AppLogLevel.Error => "ERROR",
            _ => "INFO"
        };

    private static string NormalizeSingleLine(string message) =>
        string.IsNullOrEmpty(message)
            ? string.Empty
            : message.Replace("\r\n", " ", StringComparison.Ordinal)
                     .Replace('\r', ' ')
                     .Replace('\n', ' ');

    private static string GetDefaultLogFilePath()
    {
        string appDataDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appDataDirectory, "CheatSheet", "app.log");
    }
}
