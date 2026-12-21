using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;

namespace CheatSheet.Core.Clients;

public sealed class DeepSeekVisionClient : IProviderVisionClient, IDisposable
{
    private const string ChatCompletionsEndpointUrl = "https://api.deepseek.com/chat/completions";
    private const int DefaultMaxTokens = 8192;
    private const int HighThinkingMaxTokens = 16384;
    private const int PingMaxTokens = 64;
    private const string ConnectionPingPrompt =
        "Reply with JSON: {\"finalAnswer\":\"OK\",\"explanation\":\"Connected.\"}";

    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(45);
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly ResponseFormatPayload JsonObjectResponseFormat = new(Type: "json_object");
    private static readonly ThinkingPayload EnabledThinking = new(Type: "enabled");
    private static readonly ThinkingPayload DisabledThinking = new(Type: "disabled");

    private readonly HttpClient _httpClient;
    private readonly IDisposable? _ownedHttpClient;
    private readonly TimeSpan _requestTimeout;
    private bool _disposed;

    public DeepSeekVisionClient()
    {
        // Use InfiniteTimeSpan on HttpClient so each attempt enforces its own fresh linked timeout token.
        HttpClient client = new()
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        _httpClient = client;
        _ownedHttpClient = client;
        _requestTimeout = DefaultRequestTimeout;
    }

    public DeepSeekVisionClient(HttpClient httpClient)
        : this(httpClient, DefaultRequestTimeout)
    {
    }

    internal DeepSeekVisionClient(HttpClient httpClient, TimeSpan requestTimeout)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        if (requestTimeout <= TimeSpan.Zero && requestTimeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout), "Timeout must be positive or InfiniteTimeSpan.");
        }

        _httpClient = httpClient;
        _requestTimeout = requestTimeout;
    }

    public AiProvider Provider => AiProvider.DeepSeek;

    public async Task<SolverResult> SolveAsync(
        byte[] pngImageBytes,
        string modelName,
        AppSettings settings,
        string apiKey,
        CancellationToken cancellationToken = default,
        IProgress<string>? activeModelProgress = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(settings);

        string resolvedModel = ResolveModelName(modelName);

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return SolverResult.Failure(
                SolverErrorKind.MissingApiKey,
                "DeepSeek API key is missing. Open Settings to configure your API key.",
                resolvedModel);
        }

        if (pngImageBytes is null || pngImageBytes.Length == 0)
        {
            return SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The captured image was empty.",
                resolvedModel);
        }

        string trimmedApiKey = apiKey.Trim();
        int maxTokens = ResolveMaxTokens(settings.ThinkingLevel);
        activeModelProgress?.Report(resolvedModel);

        ChatAttemptConfig primaryConfig = new(
            Thinking: EnabledThinking,
            ReasoningEffort: VisionClientHelper.FormatThinkingLevel(settings.ThinkingLevel),
            ResponseFormat: JsonObjectResponseFormat,
            MaxTokens: maxTokens);

        VisionClientHelper.HttpCallOutcome primaryOutcome = await SendAttemptAsync(
            pngImageBytes,
            resolvedModel,
            settings,
            trimmedApiKey,
            primaryConfig,
            cancellationToken).ConfigureAwait(false);

        if (!primaryOutcome.IsSuccess)
        {
            return primaryOutcome.FailureResult!;
        }

        ChatCompletionsResponseInspector.ChoiceInspection primaryChoice =
            ChatCompletionsResponseInspector.Inspect(primaryOutcome.ResponseBody);
        if (primaryChoice.EnvelopeFailure is not null)
        {
            return primaryChoice.EnvelopeFailure with { ModelUsed = resolvedModel };
        }

        if (!string.IsNullOrWhiteSpace(primaryChoice.Content))
        {
            return SolverAnswerParser.ParseStructuredAnswerText(primaryChoice.Content) with { ModelUsed = resolvedModel };
        }

        // Thinking mode can exhaust max_tokens or json_object mode can blank non-JSON content to spaces;
        // retry once without thinking or response_format so DeepSeek emits readable text.
        ChatAttemptConfig directFallbackConfig = new(
            Thinking: DisabledThinking,
            ReasoningEffort: null,
            ResponseFormat: null,
            MaxTokens: maxTokens);

        VisionClientHelper.HttpCallOutcome fallbackOutcome = await SendAttemptAsync(
            pngImageBytes,
            resolvedModel,
            settings,
            trimmedApiKey,
            directFallbackConfig,
            cancellationToken).ConfigureAwait(false);

        if (!fallbackOutcome.IsSuccess)
        {
            return fallbackOutcome.FailureResult!;
        }

        ChatCompletionsResponseInspector.ChoiceInspection fallbackChoice =
            ChatCompletionsResponseInspector.Inspect(fallbackOutcome.ResponseBody);
        if (fallbackChoice.EnvelopeFailure is not null)
        {
            return fallbackChoice.EnvelopeFailure with { ModelUsed = resolvedModel };
        }

        if (string.IsNullOrWhiteSpace(fallbackChoice.Content))
        {
            return SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                BuildEmptyContentDiagnosticMessage(primaryChoice, fallbackChoice),
                resolvedModel);
        }

        return SolverAnswerParser.ParseFlexibleAnswerText(fallbackChoice.Content) with { ModelUsed = resolvedModel };
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(
        string modelName,
        AppSettings settings,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(settings);

        string resolvedModel = ResolveModelName(modelName);

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return ConnectionTestResult.Failure(
                resolvedModel,
                0,
                "DeepSeek API key is missing. Enter your API key to test the connection.");
        }

        using HttpRequestMessage request = CreatePingRequest(resolvedModel, apiKey.Trim());
        Stopwatch stopwatch = Stopwatch.StartNew();

        VisionClientHelper.HttpCallOutcome outcome = await VisionClientHelper.SendAsync(
            _httpClient,
            request,
            "DeepSeek",
            resolvedModel,
            cancellationToken,
            _requestTimeout).ConfigureAwait(false);

        stopwatch.Stop();

        if (!outcome.IsSuccess)
        {
            return ConnectionTestResult.Failure(
                resolvedModel,
                stopwatch.ElapsedMilliseconds,
                outcome.FailureResult!.ErrorMessage);
        }

        return ConnectionTestResult.Success(
            resolvedModel,
            stopwatch.ElapsedMilliseconds,
            $"Connected to {resolvedModel} in {stopwatch.ElapsedMilliseconds} ms.");
    }

    internal static string ResolveModelName(string? modelName) =>
        string.IsNullOrWhiteSpace(modelName)
            ? AppSettings.DefaultDeepSeekModelName
            : modelName.Trim();

    internal static int ResolveMaxTokens(ThinkingLevel thinkingLevel) =>
        thinkingLevel == ThinkingLevel.High
            ? HighThinkingMaxTokens
            : DefaultMaxTokens;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ownedHttpClient?.Dispose();
    }

    private async Task<VisionClientHelper.HttpCallOutcome> SendAttemptAsync(
        byte[] pngImageBytes,
        string modelName,
        AppSettings settings,
        string apiKey,
        ChatAttemptConfig config,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = CreateChatCompletionsRequest(pngImageBytes, modelName, settings, apiKey, config);
        return await VisionClientHelper.SendAsync(
            _httpClient,
            request,
            "DeepSeek",
            modelName,
            cancellationToken,
            _requestTimeout).ConfigureAwait(false);
    }

    private static HttpRequestMessage CreateChatCompletionsRequest(
        byte[] pngImageBytes,
        string modelName,
        AppSettings settings,
        string apiKey,
        ChatAttemptConfig config)
    {
        ChatCompletionsRequestPayload payload = new(
            Model: modelName,
            Messages:
            [
                new ChatMessagePayload(
                    Role: "system",
                    Content: PromptInstructionBuilder.BuildOpenAiJsonSystemInstruction(settings)),
                new ChatMessagePayload(
                    Role: "user",
                    Content: new UserContentPartPayload[]
                    {
                        UserContentPartPayload.FromText(PromptInstructionBuilder.BuildUserPrompt(settings)),
                        UserContentPartPayload.FromPngImage(Convert.ToBase64String(pngImageBytes))
                    })
            ],
            ResponseFormat: config.ResponseFormat,
            Thinking: config.Thinking,
            ReasoningEffort: config.ReasoningEffort,
            MaxTokens: config.MaxTokens,
            Stream: false);

        return CreateJsonPostRequest(payload, apiKey);
    }

    private static HttpRequestMessage CreatePingRequest(string modelName, string apiKey)
    {
        ChatCompletionsRequestPayload payload = new(
            Model: modelName,
            Messages:
            [
                new ChatMessagePayload(Role: "user", Content: ConnectionPingPrompt)
            ],
            ResponseFormat: null,
            Thinking: DisabledThinking,
            ReasoningEffort: null,
            MaxTokens: PingMaxTokens,
            Stream: false);

        return CreateJsonPostRequest(payload, apiKey);
    }

    private static HttpRequestMessage CreateJsonPostRequest(ChatCompletionsRequestPayload payload, string apiKey)
    {
        string jsonBody = JsonSerializer.Serialize(payload, SerializerOptions);

        HttpRequestMessage request = new(HttpMethod.Post, ChatCompletionsEndpointUrl)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        return request;
    }

    private static string BuildEmptyContentDiagnosticMessage(
        ChatCompletionsResponseInspector.ChoiceInspection primaryChoice,
        ChatCompletionsResponseInspector.ChoiceInspection fallbackChoice)
    {
        string retryReason = FormatFinishReason(fallbackChoice.FinishReason);
        string retryReasoning = FormatReasoningPresence(fallbackChoice.HasReasoningContent);
        string primaryReason = FormatFinishReason(primaryChoice.FinishReason);
        string primaryReasoning = FormatReasoningPresence(primaryChoice.HasReasoningContent);

        return $"The AI response did not contain any answer text after retry " +
               $"(finish_reason: {retryReason}, reasoning_content: {retryReasoning}; " +
               $"initial finish_reason: {primaryReason}, reasoning_content: {primaryReasoning}).";
    }

    private static string FormatFinishReason(string? finishReason) =>
        string.IsNullOrWhiteSpace(finishReason) ? "unknown" : finishReason.Trim();

    private static string FormatReasoningPresence(bool hasReasoningContent) =>
        hasReasoningContent ? "non-empty" : "empty";

    private sealed record ChatAttemptConfig(
        ThinkingPayload Thinking,
        string? ReasoningEffort,
        ResponseFormatPayload? ResponseFormat,
        int MaxTokens);

    private sealed record ChatCompletionsRequestPayload(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] IReadOnlyList<ChatMessagePayload> Messages,
        [property: JsonPropertyName("response_format")] ResponseFormatPayload? ResponseFormat,
        [property: JsonPropertyName("thinking")] ThinkingPayload Thinking,
        [property: JsonPropertyName("reasoning_effort")] string? ReasoningEffort,
        [property: JsonPropertyName("max_tokens")] int MaxTokens,
        [property: JsonPropertyName("stream")] bool Stream);

    private sealed record ChatMessagePayload(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] object Content);

    private sealed record UserContentPartPayload(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("image_url")] ImageUrlPayload? ImageUrl)
    {
        public static UserContentPartPayload FromText(string text) =>
            new(Type: "text", Text: text, ImageUrl: null);

        public static UserContentPartPayload FromPngImage(string base64Data) =>
            new(Type: "image_url", Text: null, ImageUrl: new ImageUrlPayload($"data:image/png;base64,{base64Data}"));
    }

    private sealed record ImageUrlPayload(
        [property: JsonPropertyName("url")] string Url);

    private sealed record ResponseFormatPayload(
        [property: JsonPropertyName("type")] string Type);

    private sealed record ThinkingPayload(
        [property: JsonPropertyName("type")] string Type);
}
