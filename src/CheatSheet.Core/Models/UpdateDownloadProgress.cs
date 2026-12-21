namespace CheatSheet.Core.Models;

public sealed record UpdateDownloadProgress(
    long BytesReceived,
    long? TotalBytes,
    double? Percentage,
    string StatusMessage);
