namespace CheatSheet.Core.Models;

public sealed record PromptHistoryEntry(
    Guid Id,
    DateTimeOffset Timestamp,
    string PrimaryModel,
    string ModelUsed,
    bool UsedFallback,
    long DurationMs,
    bool IsSuccess,
    string FinalAnswer,
    string Explanation,
    SolverErrorKind ErrorKind,
    string ErrorMessage,
    int RegionWidth,
    int RegionHeight,
    PromptMode Mode = PromptMode.StudySolver);
