using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;

namespace CheatSheet.App.Storage;

public sealed class JsonPromptHistoryStore : IPromptHistoryStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _syncRoot = new();
    private readonly LinkedList<PromptHistoryEntry> _entries = new();
    private readonly string _historyFilePath;
    private readonly int _maxEntries;

    public JsonPromptHistoryStore()
        : this(GetDefaultHistoryFilePath(), IPromptHistoryStore.MaxEntries)
    {
    }

    public JsonPromptHistoryStore(string historyFilePath, int maxEntries = IPromptHistoryStore.MaxEntries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(historyFilePath);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxEntries, 0);

        _historyFilePath = historyFilePath;
        _maxEntries = maxEntries;

        LoadExistingEntries();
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

        PromptHistoryEntry[] snapshot;
        lock (_syncRoot)
        {
            _entries.AddFirst(entry);
            while (_entries.Count > _maxEntries)
            {
                _entries.RemoveLast();
            }

            snapshot = _entries.ToArray();
        }

        TryPersistEntries(snapshot);
        EntryRecorded?.Invoke(this, entry);
    }

    public void Clear()
    {
        lock (_syncRoot)
        {
            _entries.Clear();
        }

        TryPersistEntries([]);
        HistoryCleared?.Invoke(this, EventArgs.Empty);
    }

    private void LoadExistingEntries()
    {
        if (!File.Exists(_historyFilePath))
        {
            return;
        }

        try
        {
            string json = File.ReadAllText(_historyFilePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            List<PromptHistoryEntry?>? loaded = JsonSerializer.Deserialize<List<PromptHistoryEntry?>>(json, SerializerOptions);
            if (loaded is null || loaded.Count == 0)
            {
                return;
            }

            lock (_syncRoot)
            {
                foreach (PromptHistoryEntry? item in loaded)
                {
                    if (item is null)
                    {
                        continue;
                    }

                    if (_entries.Count >= _maxEntries)
                    {
                        break;
                    }

                    _entries.AddLast(NormalizeEntry(item));
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (JsonException)
        {
        }
    }

    private void TryPersistEntries(PromptHistoryEntry[] entries)
    {
        string tempFilePath = $"{_historyFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            EnsureParentDirectoryExists();
            string json = JsonSerializer.Serialize(entries, SerializerOptions);
            File.WriteAllText(tempFilePath, json);
            File.Move(tempFilePath, _historyFilePath, overwrite: true);
        }
        catch (IOException)
        {
            TryDeleteFile(tempFilePath);
        }
        catch (UnauthorizedAccessException)
        {
            TryDeleteFile(tempFilePath);
        }
        catch (ArgumentException)
        {
            TryDeleteFile(tempFilePath);
        }
    }

    private void EnsureParentDirectoryExists()
    {
        string? directory = Path.GetDirectoryName(_historyFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static PromptHistoryEntry NormalizeEntry(PromptHistoryEntry entry) =>
        entry with
        {
            Id = entry.Id == Guid.Empty ? Guid.NewGuid() : entry.Id,
            PrimaryModel = entry.PrimaryModel ?? string.Empty,
            ModelUsed = entry.ModelUsed ?? string.Empty,
            FinalAnswer = entry.FinalAnswer ?? string.Empty,
            Explanation = entry.Explanation ?? string.Empty,
            ErrorMessage = entry.ErrorMessage ?? string.Empty,
            DurationMs = Math.Max(0, entry.DurationMs),
            RegionWidth = Math.Max(0, entry.RegionWidth),
            RegionHeight = Math.Max(0, entry.RegionHeight)
        };

    private static string GetDefaultHistoryFilePath()
    {
        string appDataDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appDataDirectory, "CheatSheet", "history.json");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
