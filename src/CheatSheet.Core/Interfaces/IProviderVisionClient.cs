using CheatSheet.Core.Models;

namespace CheatSheet.Core.Interfaces;

public interface IProviderVisionClient
{
    AiProvider Provider { get; }

    Task<SolverResult> SolveAsync(
        byte[] pngImageBytes,
        string modelName,
        AppSettings settings,
        string apiKey,
        CancellationToken cancellationToken = default,
        IProgress<string>? activeModelProgress = null);

    Task<ConnectionTestResult> TestConnectionAsync(
        string modelName,
        AppSettings settings,
        string apiKey,
        CancellationToken cancellationToken = default);
}
