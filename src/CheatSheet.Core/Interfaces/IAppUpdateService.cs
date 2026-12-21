using CheatSheet.Core.Models;

namespace CheatSheet.Core.Interfaces;

public interface IAppUpdateService
{
    string CurrentVersion { get; }

    Task<UpdateCheckResult> CheckForUpdatesAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default);

    Task<string> DownloadUpdateAsync(
        UpdateCheckResult update,
        AppSettings settings,
        string destinationDirectory,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
