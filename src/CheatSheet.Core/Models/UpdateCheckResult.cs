namespace CheatSheet.Core.Models;

public sealed record UpdateCheckResult
{
    private UpdateCheckResult(
        UpdateCheckStatus status,
        string currentVersion,
        string latestVersion,
        string releaseTag,
        string releaseName,
        string releaseNotes,
        string releasePageUrl,
        string assetName,
        string assetDownloadUrl,
        long assetSizeBytes,
        string checksumDownloadUrl,
        string errorMessage)
    {
        Status = status;
        CurrentVersion = currentVersion;
        LatestVersion = latestVersion;
        ReleaseTag = releaseTag;
        ReleaseName = releaseName;
        ReleaseNotes = releaseNotes;
        ReleasePageUrl = releasePageUrl;
        AssetName = assetName;
        AssetDownloadUrl = assetDownloadUrl;
        AssetSizeBytes = assetSizeBytes;
        ChecksumDownloadUrl = checksumDownloadUrl;
        ErrorMessage = errorMessage;
    }

    public UpdateCheckStatus Status { get; }
    public string CurrentVersion { get; }
    public string LatestVersion { get; }
    public string ReleaseTag { get; }
    public string ReleaseName { get; }
    public string ReleaseNotes { get; }
    public string ReleasePageUrl { get; }
    public string AssetName { get; }
    public string AssetDownloadUrl { get; }
    public long AssetSizeBytes { get; }
    public string ChecksumDownloadUrl { get; }
    public string ErrorMessage { get; }

    public static UpdateCheckResult UpToDate(
        string currentVersion,
        string latestVersion,
        string releaseTag = "",
        string releasePageUrl = "",
        string releaseName = "",
        string releaseNotes = "") =>
        new(
            status: UpdateCheckStatus.UpToDate,
            currentVersion: currentVersion ?? string.Empty,
            latestVersion: latestVersion ?? string.Empty,
            releaseTag: releaseTag ?? string.Empty,
            releaseName: releaseName ?? string.Empty,
            releaseNotes: releaseNotes ?? string.Empty,
            releasePageUrl: releasePageUrl ?? string.Empty,
            assetName: string.Empty,
            assetDownloadUrl: string.Empty,
            assetSizeBytes: 0,
            checksumDownloadUrl: string.Empty,
            errorMessage: string.Empty);

    public static UpdateCheckResult Available(
        string currentVersion,
        string latestVersion,
        string releaseTag,
        string releaseName,
        string releaseNotes,
        string releasePageUrl,
        string assetName,
        string assetDownloadUrl,
        long assetSizeBytes,
        string checksumDownloadUrl = "")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(assetSizeBytes);

        return new UpdateCheckResult(
            status: UpdateCheckStatus.UpdateAvailable,
            currentVersion: currentVersion ?? string.Empty,
            latestVersion: latestVersion ?? string.Empty,
            releaseTag: releaseTag ?? string.Empty,
            releaseName: releaseName ?? string.Empty,
            releaseNotes: releaseNotes ?? string.Empty,
            releasePageUrl: releasePageUrl ?? string.Empty,
            assetName: assetName ?? string.Empty,
            assetDownloadUrl: assetDownloadUrl ?? string.Empty,
            assetSizeBytes: assetSizeBytes,
            checksumDownloadUrl: checksumDownloadUrl ?? string.Empty,
            errorMessage: string.Empty);
    }

    public static UpdateCheckResult Failure(
        UpdateCheckStatus status,
        string currentVersion,
        string errorMessage)
    {
        if (status is UpdateCheckStatus.UpToDate or UpdateCheckStatus.UpdateAvailable)
        {
            throw new ArgumentException("Failure result must specify a failure status.", nameof(status));
        }

        return new UpdateCheckResult(
            status: status,
            currentVersion: currentVersion ?? string.Empty,
            latestVersion: string.Empty,
            releaseTag: string.Empty,
            releaseName: string.Empty,
            releaseNotes: string.Empty,
            releasePageUrl: string.Empty,
            assetName: string.Empty,
            assetDownloadUrl: string.Empty,
            assetSizeBytes: 0,
            checksumDownloadUrl: string.Empty,
            errorMessage: errorMessage ?? string.Empty);
    }
}
