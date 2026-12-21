using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;

namespace CheatSheet.Core.Clients;

public sealed class FallbackAiVisionClient : IAiVisionClient
{
    private const string LogCategory = "Solver";

    private readonly IProviderVisionClient _geminiClient;
    private readonly IProviderVisionClient _deepSeekClient;
    private readonly IProviderVisionClient _openAiCompatibleClient;
    private readonly ISecretProtector _secretProtector;
    private readonly IAppLogger? _logger;

    public FallbackAiVisionClient(
        IProviderVisionClient geminiClient,
        IProviderVisionClient deepSeekClient,
        IProviderVisionClient openAiCompatibleClient,
        ISecretProtector secretProtector,
        IAppLogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(geminiClient);
        ArgumentNullException.ThrowIfNull(deepSeekClient);
        ArgumentNullException.ThrowIfNull(openAiCompatibleClient);
        ArgumentNullException.ThrowIfNull(secretProtector);

        _geminiClient = geminiClient;
        _deepSeekClient = deepSeekClient;
        _openAiCompatibleClient = openAiCompatibleClient;
        _secretProtector = secretProtector;
        _logger = logger;
    }

    public async Task<SolverResult> SolveAsync(
        byte[] pngImageBytes,
        AppSettings settings,
        string apiKey,
        CancellationToken cancellationToken = default,
        IProgress<string>? activeModelProgress = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        AiProvider primaryProvider = settings.PrimaryProvider;
        string primaryModel = settings.ResolvePrimaryModelName();

        SolverResult? primaryResult = null;
        if (IsProviderReady(primaryProvider, apiKey, settings))
        {
            primaryResult = await ExecutePrimaryAsync(
                pngImageBytes,
                primaryProvider,
                primaryModel,
                settings,
                apiKey,
                cancellationToken,
                activeModelProgress).ConfigureAwait(false);

            if (primaryResult.IsSuccess || primaryResult.ErrorKind == SolverErrorKind.Cancelled)
            {
                return primaryResult;
            }
        }

        if (TryGetFallbackApiKey(settings, apiKey, out string fallbackApiKey))
        {
            if (primaryResult is null)
            {
                return await ExecuteDirectFallbackAsync(
                    pngImageBytes,
                    settings,
                    fallbackApiKey,
                    cancellationToken,
                    activeModelProgress).ConfigureAwait(false);
            }

            return await ExecuteFallbackAfterFailureAsync(
                pngImageBytes,
                settings,
                fallbackApiKey,
                primaryResult,
                cancellationToken,
                activeModelProgress).ConfigureAwait(false);
        }

        if (primaryResult is not null)
        {
            _logger?.LogError(
                LogCategory,
                $"{FormatProviderName(primaryProvider)} ({primaryModel}) failed ({primaryResult.ErrorKind}): {primaryResult.ErrorMessage}");
            return primaryResult;
        }

        _logger?.LogError(
            LogCategory,
            $"{FormatProviderName(primaryProvider)} API key is missing and no fallback is available.");

        return SolverResult.Failure(
            SolverErrorKind.MissingApiKey,
            $"{FormatProviderName(primaryProvider)} API key is missing. Open Settings to configure your API key.",
            primaryModel);
    }

    public Task<ConnectionTestResult> TestConnectionAsync(
        AiProvider provider,
        string modelName,
        AppSettings settings,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        IProviderVisionClient client = ResolveClient(provider);
        return client.TestConnectionAsync(modelName, settings, apiKey, cancellationToken);
    }

    private async Task<SolverResult> ExecutePrimaryAsync(
        byte[] pngImageBytes,
        AiProvider primaryProvider,
        string primaryModel,
        AppSettings settings,
        string apiKey,
        CancellationToken cancellationToken,
        IProgress<string>? activeModelProgress)
    {
        _logger?.LogInfo(LogCategory, $"Solving with {FormatProviderName(primaryProvider)} ({primaryModel})...");

        IProviderVisionClient primaryClient = ResolveClient(primaryProvider);
        SolverResult result = await primaryClient
            .SolveAsync(pngImageBytes, primaryModel, settings, apiKey, cancellationToken, activeModelProgress)
            .ConfigureAwait(false);

        if (result.IsSuccess)
        {
            _logger?.LogInfo(LogCategory, $"Solved with {FormatProviderName(primaryProvider)} ({primaryModel}).");
        }
        else if (result.ErrorKind == SolverErrorKind.Cancelled)
        {
            _logger?.LogInfo(LogCategory, $"Solve cancelled on {FormatProviderName(primaryProvider)} ({primaryModel}).");
        }

        return result;
    }

    private async Task<SolverResult> ExecuteDirectFallbackAsync(
        byte[] pngImageBytes,
        AppSettings settings,
        string fallbackApiKey,
        CancellationToken cancellationToken,
        IProgress<string>? activeModelProgress)
    {
        AiProvider primaryProvider = settings.PrimaryProvider;
        AiProvider fallbackProvider = settings.FallbackProvider;
        string fallbackModel = settings.ResolveFallbackModelName();

        _logger?.LogWarning(
            LogCategory,
            $"{FormatProviderName(primaryProvider)} API key is missing; using fallback {FormatProviderName(fallbackProvider)} ({fallbackModel}).");

        IProviderVisionClient fallbackClient = ResolveClient(fallbackProvider);
        SolverResult result = await fallbackClient
            .SolveAsync(pngImageBytes, fallbackModel, settings, fallbackApiKey, cancellationToken, activeModelProgress)
            .ConfigureAwait(false);

        LogFallbackOutcome(fallbackProvider, fallbackModel, result);

        string resolvedModelUsed = string.IsNullOrWhiteSpace(result.ModelUsed) ? fallbackModel : result.ModelUsed;
        return result with { ModelUsed = resolvedModelUsed, UsedFallback = true };
    }

    private async Task<SolverResult> ExecuteFallbackAfterFailureAsync(
        byte[] pngImageBytes,
        AppSettings settings,
        string fallbackApiKey,
        SolverResult primaryResult,
        CancellationToken cancellationToken,
        IProgress<string>? activeModelProgress)
    {
        AiProvider primaryProvider = settings.PrimaryProvider;
        string primaryModel = string.IsNullOrWhiteSpace(primaryResult.ModelUsed)
            ? settings.ResolvePrimaryModelName()
            : primaryResult.ModelUsed;

        AiProvider fallbackProvider = settings.FallbackProvider;
        string fallbackModel = settings.ResolveFallbackModelName();
        string fallbackLabel = $"{fallbackModel} (fallback)";

        _logger?.LogWarning(
            LogCategory,
            $"{FormatProviderName(primaryProvider)} ({primaryModel}) failed ({primaryResult.ErrorKind}): {primaryResult.ErrorMessage}. " +
            $"Falling back to {FormatProviderName(fallbackProvider)} ({fallbackModel}).");

        activeModelProgress?.Report(fallbackLabel);

        // Pass null for activeModelProgress so the inner client does not overwrite the "(fallback)" suffix.
        IProviderVisionClient fallbackClient = ResolveClient(fallbackProvider);
        SolverResult fallbackResult = await fallbackClient
            .SolveAsync(pngImageBytes, fallbackModel, settings, fallbackApiKey, cancellationToken, activeModelProgress: null)
            .ConfigureAwait(false);

        LogFallbackOutcome(fallbackProvider, fallbackModel, fallbackResult);

        if (fallbackResult.IsSuccess || fallbackResult.ErrorKind == SolverErrorKind.Cancelled)
        {
            return fallbackResult with { ModelUsed = fallbackLabel, UsedFallback = true };
        }

        string combinedError =
            $"{FormatProviderName(primaryProvider)} ({primaryModel}): {primaryResult.ErrorMessage} | " +
            $"{FormatProviderName(fallbackProvider)} fallback ({fallbackModel}): {fallbackResult.ErrorMessage}";

        return SolverResult.Failure(fallbackResult.ErrorKind, combinedError, fallbackLabel) with { UsedFallback = true };
    }

    private void LogFallbackOutcome(AiProvider fallbackProvider, string fallbackModel, SolverResult result)
    {
        if (result.IsSuccess)
        {
            _logger?.LogInfo(LogCategory, $"Fallback succeeded with {FormatProviderName(fallbackProvider)} ({fallbackModel}).");
            return;
        }

        if (result.ErrorKind == SolverErrorKind.Cancelled)
        {
            _logger?.LogInfo(LogCategory, $"Fallback cancelled on {FormatProviderName(fallbackProvider)} ({fallbackModel}).");
            return;
        }

        _logger?.LogError(
            LogCategory,
            $"Fallback {FormatProviderName(fallbackProvider)} ({fallbackModel}) failed ({result.ErrorKind}): {result.ErrorMessage}");
    }

    private bool TryGetFallbackApiKey(AppSettings settings, string primaryApiKey, out string fallbackApiKey)
    {
        if (!settings.EnableFallback)
        {
            fallbackApiKey = string.Empty;
            return false;
        }

        if (settings.FallbackProvider == settings.PrimaryProvider && !string.IsNullOrWhiteSpace(primaryApiKey))
        {
            fallbackApiKey = primaryApiKey;
            return true;
        }

        fallbackApiKey = _secretProtector.UnprotectOrEmpty(settings.GetEncryptedApiKey(settings.FallbackProvider));
        return IsProviderReady(settings.FallbackProvider, fallbackApiKey, settings);
    }

    private static bool IsProviderReady(AiProvider provider, string apiKey, AppSettings settings) =>
        !string.IsNullOrWhiteSpace(apiKey) ||
        (provider == AiProvider.OpenAiCompatible && AppSettings.IsLocalEndpoint(settings.OpenAiCompatibleBaseUrl));

    private IProviderVisionClient ResolveClient(AiProvider provider) =>
        provider switch
        {
            AiProvider.Gemini => _geminiClient,
            AiProvider.DeepSeek => _deepSeekClient,
            AiProvider.OpenAiCompatible => _openAiCompatibleClient,
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unsupported AI provider.")
        };

    private static string FormatProviderName(AiProvider provider) =>
        provider switch
        {
            AiProvider.Gemini => "Gemini",
            AiProvider.DeepSeek => "DeepSeek",
            AiProvider.OpenAiCompatible => "OpenAI-Compatible",
            _ => provider.ToString()
        };
}
