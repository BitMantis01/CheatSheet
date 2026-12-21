using CheatSheet.Core.Models;

namespace CheatSheet.Core.Interfaces;

public interface IAiVisionClient
{
    Task<SolverResult> SolveAsync(
        byte[] pngImageBytes,
        AppSettings settings,
        string apiKey,
        CancellationToken cancellationToken = default,
        IProgress<string>? activeModelProgress = null);
}
