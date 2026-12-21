using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class InMemoryPromptHistoryStoreTests
{
    [Fact]
    public void Record_ExceedingMaxEntries_RetainsOnlyNewestTwentyInNewestFirstOrder()
    {
        InMemoryPromptHistoryStore store = new();

        for (int index = 1; index <= 25; index++)
        {
            store.Record(CreateEntry($"Answer {index}"));
        }

        IReadOnlyList<PromptHistoryEntry> entries = store.GetEntries();

        Assert.Equal(IPromptHistoryStore.MaxEntries, entries.Count);
        Assert.Equal(20, entries.Count);
        Assert.Equal("Answer 25", entries[0].FinalAnswer);
        Assert.Equal("Answer 6", entries[^1].FinalAnswer);
    }

    [Fact]
    public void Record_RaisesEntryRecordedEventAndReturnsIsolatedSnapshots()
    {
        InMemoryPromptHistoryStore store = new();
        List<PromptHistoryEntry> observedEvents = [];
        store.EntryRecorded += (_, entry) => observedEvents.Add(entry);

        PromptHistoryEntry first = CreateEntry("First");
        store.Record(first);
        IReadOnlyList<PromptHistoryEntry> firstSnapshot = store.GetEntries();

        PromptHistoryEntry second = CreateEntry("Second");
        store.Record(second);

        Assert.Equal([first, second], observedEvents);
        Assert.Single(firstSnapshot);
        Assert.Equal(2, store.GetEntries().Count);
        Assert.Equal(second, store.GetEntries()[0]);
    }

    [Fact]
    public void Clear_RemovesAllEntriesAndRaisesHistoryClearedEvent()
    {
        InMemoryPromptHistoryStore store = new();
        int clearedCount = 0;
        store.HistoryCleared += (_, _) => clearedCount++;

        store.Record(CreateEntry("One"));
        store.Record(CreateEntry("Two"));

        store.Clear();

        Assert.Empty(store.GetEntries());
        Assert.Equal(1, clearedCount);
    }

    [Fact]
    public void Record_NullEntry_ThrowsArgumentNullException()
    {
        InMemoryPromptHistoryStore store = new();

        Assert.Throws<ArgumentNullException>(() => store.Record(null!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Constructor_NonPositiveMaxEntries_ThrowsArgumentOutOfRangeException(int invalidMax)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new InMemoryPromptHistoryStore(invalidMax));
    }

    private static PromptHistoryEntry CreateEntry(string finalAnswer) =>
        new(
            Id: Guid.NewGuid(),
            Timestamp: DateTimeOffset.UtcNow,
            PrimaryModel: "gemini-4-hydrogen",
            ModelUsed: "gemini-4-hydrogen",
            UsedFallback: false,
            DurationMs: 250,
            IsSuccess: true,
            FinalAnswer: finalAnswer,
            Explanation: $"Explanation for {finalAnswer}",
            ErrorKind: SolverErrorKind.None,
            ErrorMessage: string.Empty,
            RegionWidth: 200,
            RegionHeight: 100);
}
