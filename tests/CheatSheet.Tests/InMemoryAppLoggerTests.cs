using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class InMemoryAppLoggerTests
{
    [Fact]
    public void LogMethods_RecordLevelsCategoriesAndMessagesAndRaiseEntryLogged()
    {
        InMemoryAppLogger logger = new();
        List<AppLogEntry> observed = [];
        logger.EntryLogged += (_, entry) => observed.Add(entry);

        logger.LogInfo("Startup", "App started");
        logger.LogWarning("Solver", "Falling back");
        logger.LogError("Error", "Request failed");

        IReadOnlyList<AppLogEntry> entries = logger.GetEntries();

        Assert.Equal(3, entries.Count);
        Assert.Equal(entries, observed);

        Assert.Equal(AppLogLevel.Info, entries[0].Level);
        Assert.Equal("Startup", entries[0].Category);
        Assert.Equal("App started", entries[0].Message);

        Assert.Equal(AppLogLevel.Warning, entries[1].Level);
        Assert.Equal("Solver", entries[1].Category);
        Assert.Equal("Falling back", entries[1].Message);

        Assert.Equal(AppLogLevel.Error, entries[2].Level);
        Assert.Equal("Error", entries[2].Category);
        Assert.Equal("Request failed", entries[2].Message);
    }

    [Fact]
    public void LogInfo_ExceedingDefaultCapOf500_RetainsNewest500InChronologicalOrder()
    {
        InMemoryAppLogger logger = new();

        for (int index = 1; index <= 525; index++)
        {
            logger.LogInfo("Perf", $"Entry {index}");
        }

        IReadOnlyList<AppLogEntry> entries = logger.GetEntries();

        Assert.Equal(InMemoryAppLogger.DefaultMaxEntries, entries.Count);
        Assert.Equal(500, entries.Count);
        Assert.Equal("Entry 26", entries[0].Message);
        Assert.Equal("Entry 525", entries[^1].Message);
    }

    [Fact]
    public void Clear_EmptiesEntriesAndRaisesLogsClearedEvent()
    {
        InMemoryAppLogger logger = new();
        int clearedCount = 0;
        logger.LogsCleared += (_, _) => clearedCount++;

        logger.LogInfo("Startup", "Hello");
        logger.Clear();

        Assert.Empty(logger.GetEntries());
        Assert.Equal(1, clearedCount);
    }

    [Fact]
    public void LogInfo_WhitespaceCategory_DefaultsToGeneral()
    {
        InMemoryAppLogger logger = new();

        logger.LogInfo("   ", "Message");

        AppLogEntry entry = Assert.Single(logger.GetEntries());
        Assert.Equal("General", entry.Category);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void Constructor_NonPositiveMaxEntries_ThrowsArgumentOutOfRangeException(int invalidMax)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new InMemoryAppLogger(invalidMax));
    }
}
