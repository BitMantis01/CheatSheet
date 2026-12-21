using System.Globalization;
using CheatSheet.Core.Models;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace CheatSheet.App.UI;

internal sealed class HistoryEntryViewModel
{
    private const int MaxCardPreviewLength = 96;

    private static readonly WpfBrush SuccessDotBrush = CreateFrozenBrush(0x34, 0xD3, 0x99);
    private static readonly WpfBrush ErrorDotBrush = CreateFrozenBrush(0xF8, 0x71, 0x71);
    private static readonly WpfBrush PrimaryModelBadgeBg = CreateFrozenBrush(0x1E, 0x29, 0x3B);
    private static readonly WpfBrush PrimaryModelBadgeFg = CreateFrozenBrush(0x93, 0xC5, 0xFD);
    private static readonly WpfBrush FallbackModelBadgeBg = CreateFrozenBrush(0x3B, 0x26, 0x0B);
    private static readonly WpfBrush FallbackModelBadgeFg = CreateFrozenBrush(0xFB, 0xBF, 0x24);

    public HistoryEntryViewModel(PromptHistoryEntry entry)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));

        DateTimeOffset localTime = entry.Timestamp.ToLocalTime();
        ClockTimestamp = localTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        FullTimestamp = localTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        DurationLabel = FormatDuration(entry.DurationMs);
        DimensionsLabel = entry.RegionWidth > 0 && entry.RegionHeight > 0
            ? $"{entry.RegionWidth} × {entry.RegionHeight} px"
            : "—";

        ModelBadgeText = string.IsNullOrWhiteSpace(entry.ModelUsed) ? "Unknown model" : entry.ModelUsed.Trim();
        PrimaryModelText = string.IsNullOrWhiteSpace(entry.PrimaryModel) ? ModelBadgeText : entry.PrimaryModel.Trim();

        CardSummary = entry.IsSuccess
            ? BuildCardSummary(entry.FinalAnswer, "(No final answer returned)")
            : BuildCardSummary(entry.ErrorMessage, $"Error: {entry.ErrorKind}");

        StatusDotBrush = entry.IsSuccess ? SuccessDotBrush : ErrorDotBrush;
        ModelBadgeBackground = entry.UsedFallback ? FallbackModelBadgeBg : PrimaryModelBadgeBg;
        ModelBadgeForeground = entry.UsedFallback ? FallbackModelBadgeFg : PrimaryModelBadgeFg;
    }

    public PromptHistoryEntry Entry { get; }
    public string ClockTimestamp { get; }
    public string FullTimestamp { get; }
    public string DurationLabel { get; }
    public string DimensionsLabel { get; }
    public string ModelBadgeText { get; }
    public string PrimaryModelText { get; }
    public string CardSummary { get; }
    public WpfBrush StatusDotBrush { get; }
    public WpfBrush ModelBadgeBackground { get; }
    public WpfBrush ModelBadgeForeground { get; }

    public bool MatchesFilter(string filterText)
    {
        if (string.IsNullOrWhiteSpace(filterText))
        {
            return true;
        }

        string needle = filterText.Trim();
        return ContainsIgnoreCase(Entry.FinalAnswer, needle)
            || ContainsIgnoreCase(Entry.Explanation, needle)
            || ContainsIgnoreCase(Entry.ModelUsed, needle)
            || ContainsIgnoreCase(Entry.PrimaryModel, needle)
            || ContainsIgnoreCase(Entry.ErrorMessage, needle)
            || ContainsIgnoreCase(Entry.ErrorKind.ToString(), needle);
    }

    public string BuildCopyableAnswer() =>
        Entry.IsSuccess
            ? Entry.FinalAnswer.Trim()
            : Entry.ErrorMessage.Trim();

    public string BuildCopyableFullText()
    {
        string fallbackNote = Entry.UsedFallback ? " (Fallback)" : string.Empty;
        string header = $"[{FullTimestamp}] {ModelBadgeText}{fallbackNote} · {DurationLabel} · {DimensionsLabel}";

        if (!Entry.IsSuccess)
        {
            return $"{header}{Environment.NewLine}Error ({Entry.ErrorKind}): {Entry.ErrorMessage.Trim()}";
        }

        string answer = Entry.FinalAnswer.Trim();
        string explanation = Entry.Explanation.Trim();

        return string.IsNullOrEmpty(explanation)
            ? $"{header}{Environment.NewLine}{Environment.NewLine}Final Answer:{Environment.NewLine}{answer}"
            : $"{header}{Environment.NewLine}{Environment.NewLine}Final Answer:{Environment.NewLine}{answer}{Environment.NewLine}{Environment.NewLine}Explanation:{Environment.NewLine}{explanation}";
    }

    private static string BuildCardSummary(string rawText, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return fallback;
        }

        string singleLine = rawText
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();

        return singleLine.Length <= MaxCardPreviewLength
            ? singleLine
            : $"{singleLine[..(MaxCardPreviewLength - 1)].TrimEnd()}…";
    }

    private static string FormatDuration(long durationMs)
    {
        if (durationMs < 1000)
        {
            return $"{Math.Max(0, durationMs)}ms";
        }

        return $"{durationMs / 1000.0:0.0}s";
    }

    private static bool ContainsIgnoreCase(string? source, string needle) =>
        !string.IsNullOrEmpty(source) &&
        source.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private static WpfSolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new WpfSolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

internal sealed class LogEntryViewModel
{
    private static readonly WpfBrush InfoBg = CreateFrozenBrush(0x17, 0x25, 0x3D);
    private static readonly WpfBrush InfoFg = CreateFrozenBrush(0x38, 0xBD, 0xF8);
    private static readonly WpfBrush WarnBg = CreateFrozenBrush(0x3B, 0x26, 0x0B);
    private static readonly WpfBrush WarnFg = CreateFrozenBrush(0xFB, 0xBF, 0x24);
    private static readonly WpfBrush ErrorBg = CreateFrozenBrush(0x3F, 0x15, 0x18);
    private static readonly WpfBrush ErrorFg = CreateFrozenBrush(0xF8, 0x71, 0x71);

    public LogEntryViewModel(AppLogEntry entry)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        ClockTimestamp = $"[{entry.Timestamp.ToLocalTime():HH:mm:ss}]";
        CategoryLabel = $"[{entry.Category}]";
        Message = entry.Message;

        (LevelText, LevelBackground, LevelForeground) = entry.Level switch
        {
            AppLogLevel.Warning => ("WARN", WarnBg, WarnFg),
            AppLogLevel.Error => ("ERROR", ErrorBg, ErrorFg),
            _ => ("INFO", InfoBg, InfoFg)
        };
    }

    public AppLogEntry Entry { get; }
    public string ClockTimestamp { get; }
    public string LevelText { get; }
    public string CategoryLabel { get; }
    public string Message { get; }
    public WpfBrush LevelBackground { get; }
    public WpfBrush LevelForeground { get; }

    public bool MatchesFilter(AppLogLevel? levelFilter, string searchText)
    {
        if (levelFilter.HasValue && Entry.Level != levelFilter.Value)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(searchText))
        {
            return true;
        }

        string needle = searchText.Trim();
        return Entry.Category.Contains(needle, StringComparison.OrdinalIgnoreCase)
            || Entry.Message.Contains(needle, StringComparison.OrdinalIgnoreCase)
            || LevelText.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    private static WpfSolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new WpfSolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

internal sealed record LogLevelFilterOption(string Label, AppLogLevel? Level)
{
    public override string ToString() => Label;
}
