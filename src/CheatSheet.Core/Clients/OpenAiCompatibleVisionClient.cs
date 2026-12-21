using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;

namespace CheatSheet.Core.Clients;

public sealed class OpenAiCompatibleVisionClient : IProviderVisionClient, IDisposable
{
    private const string ProviderDisplayName = "OpenAI-Compatible";
    private const string ChatCompletionsSuffix = "/chat/completions";
    private const int DefaultMaxTokens = 4096;
    private const int PingMaxTokens = 64;
    private const string ConnectionPingPrompt =
        "Reply with JSON: {\"finalAnswer\":\"OK\",\"explanation\":\"Connected.\"}";

    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(45);
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly ResponseFormatPayload JsonObjectResponseFormat = new(Type: "json_object");

    private readonly HttpClient _httpClient;
    private readonly IDisposable? _ownedHttpClient;
    private readonly TimeSpan _requestTimeout;
    private bool _disposed;

    public OpenAiCompatibleVisionClient()
    {
        // Use InfiniteTimeSpan on HttpClient so each attempt enforces its own independent linked timeout token.
        HttpClient client = new()
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        _httpClient = client;
        _ownedHttpClient = client;
        _requestTimeout = DefaultRequestTimeout;
    }

    public OpenAiCompatibleVisionClient(HttpClient httpClient)
        : this(httpClient, DefaultRequestTimeout)
    {
    }

    internal OpenAiCompatibleVisionClient(HttpClient httpClient, TimeSpan requestTimeout)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        if (requestTimeout <= TimeSpan.Zero && requestTimeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout), "Timeout must be positive or InfiniteTimeSpan.");
        }

        _httpClient = httpClient;
        _requestTimeout = requestTimeout;
    }

    public AiProvider Provider => AiProvider.OpenAiCompatible;

    public static Uri ResolveChatCompletionsUri(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new ArgumentException("Base URL must not be empty.", nameof(baseUrl));
        }

        string trimmed = baseUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsedUri) ||
            (parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Base URL must be an absolute http:// or https:// URI.", nameof(baseUrl));
        }

        string normalizedPath = parsedUri.AbsolutePath.TrimEnd('/');
        if (!normalizedPath.EndsWith(ChatCompletionsSuffix, StringComparison.OrdinalIgnoreCase))
        {
            normalizedPath = $"{normalizedPath}{ChatCompletionsSuffix}";
        }

        UriBuilder builder = new(parsedUri)
        {
            Path = normalizedPath
        };

        return builder.Uri;
    }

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
        if (!TryResolveEndpointUri(settings.OpenAiCompatibleBaseUrl, out Uri? endpointUri))
        {
            return SolverResult.Failure(
                SolverErrorKind.Unknown,
                "OpenAI-compatible base URL is invalid. Enter a valid http:// or https:// endpoint in Settings.",
                resolvedModel);
        }

        if (!AppSettings.IsLocalEndpoint(settings.OpenAiCompatibleBaseUrl) &&
            string.IsNullOrWhiteSpace(apiKey))
        {
            return SolverResult.Failure(
                SolverErrorKind.MissingApiKey,
                "OpenAI-compatible API key is missing. Open Settings to configure your API key or use a local endpoint.",
                resolvedModel);
        }

        if (pngImageBytes is null || pngImageBytes.Length == 0)
        {
            return SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The captured image was empty.",
                resolvedModel);
        }

        string trimmedApiKey = apiKey?.Trim() ?? string.Empty;
        activeModelProgress?.Report(resolvedModel);

        VisionClientHelper.HttpCallOutcome primaryOutcome = await SendSolveAttemptAsync(
            endpointUri!,
            pngImageBytes,
            resolvedModel,
            settings,
            trimmedApiKey,
            JsonObjectResponseFormat,
            cancellationToken).ConfigureAwait(false);

        if (!primaryOutcome.IsSuccess)
        {
            if (primaryOutcome.StatusCode == HttpStatusCode.BadRequest)
            {
                return await RetryWithoutResponseFormatAsync(
                    endpointUri!,
                    pngImageBytes,
                    resolvedModel,
                    settings,
                    trimmedApiKey,
                    cancellationToken).ConfigureAwait(false);
            }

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

        return await RetryWithoutResponseFormatAsync(
            endpointUri!,
            pngImageBytes,
            resolvedModel,
            settings,
            trimmedApiKey,
            cancellationToken).ConfigureAwait(false);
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
        if (!TryResolveEndpointUri(settings.OpenAiCompatibleBaseUrl, out Uri? endpointUri))
        {
            return ConnectionTestResult.Failure(
                resolvedModel,
                0,
                "OpenAI-compatible base URL is invalid. Enter a valid http:// or https:// endpoint.");
        }

        if (!AppSettings.IsLocalEndpoint(settings.OpenAiCompatibleBaseUrl) &&
            string.IsNullOrWhiteSpace(apiKey))
        {
            return ConnectionTestResult.Failure(
                resolvedModel,
                0,
                "API key is missing. Enter an API key or use a local endpoint.");
        }

        using HttpRequestMessage request = CreatePingRequest(endpointUri!, resolvedModel, apiKey?.Trim() ?? string.Empty);
        Stopwatch stopwatch = Stopwatch.StartNew();

        VisionClientHelper.HttpCallOutcome outcome = await VisionClientHelper.SendAsync(
            _httpClient,
            request,
            ProviderDisplayName,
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
            ? AppSettings.DefaultOpenAiCompatibleModelName
            : modelName.Trim();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ownedHttpClient?.Dispose();
    }

    private async Task<SolverResult> RetryWithoutResponseFormatAsync(
        Uri endpointUri,
        byte[] pngImageBytes,
        string modelName,
        AppSettings settings,
        string apiKey,
        CancellationToken cancellationToken)
    {
        VisionClientHelper.HttpCallOutcome retryOutcome = await SendSolveAttemptAsync(
            endpointUri,
            pngImageBytes,
            modelName,
            settings,
            apiKey,
            responseFormat: null,
            cancellationToken).ConfigureAwait(false);

        if (!retryOutcome.IsSuccess)
        {
            return retryOutcome.FailureResult!;
        }

        ChatCompletionsResponseInspector.ChoiceInspection retryChoice =
            ChatCompletionsResponseInspector.Inspect(retryOutcome.ResponseBody);
        if (retryChoice.EnvelopeFailure is not null)
        {
            return retryChoice.EnvelopeFailure with { ModelUsed = modelName };
        }

        if (string.IsNullOrWhiteSpace(retryChoice.Content))
        {
            return SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The AI response did not contain any answer text after retry.",
                modelName);
        }

        return SolverAnswerParser.ParseFlexibleAnswerText(retryChoice.Content) with { ModelUsed = modelName };
    }

    private async Task<VisionClientHelper.HttpCallOutcome> SendSolveAttemptAsync(
        Uri endpointUri,
        byte[] pngImageBytes,
        string modelName,
        AppSettings settings,
        string apiKey,
        ResponseFormatPayload? responseFormat,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = CreateSolveRequest(
            endpointUri,
            pngImageBytes,
            modelName,
            settings,
            apiKey,
            responseFormat);

        return await VisionClientHelper.SendAsync(
            _httpClient,
            request,
            ProviderDisplayName,
            modelName,
            cancellationToken,
            _requestTimeout).ConfigureAwait(false);
    }

    private static HttpRequestMessage CreateSolveRequest(
        Uri endpointUri,
        byte[] pngImageBytes,
        string modelName,
        AppSettings settings,
        string apiKey,
        ResponseFormatPayload? responseFormat)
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
            ResponseFormat: responseFormat,
            MaxTokens: DefaultMaxTokens,
            Stream: false);

        return CreateJsonPostRequest(endpointUri, payload, apiKey);
    }

    private static HttpRequestMessage CreatePingRequest(
        Uri endpointUri,
        string modelName,
        string apiKey)
    {
        ChatCompletionsRequestPayload payload = new(
            Model: modelName,
            Messages:
            [
                new ChatMessagePayload(Role: "user", Content: ConnectionPingPrompt)
            ],
            ResponseFormat: null,
            MaxTokens: PingMaxTokens,
            Stream: false);

        return CreateJsonPostRequest(endpointUri, payload, apiKey);
    }

    private static HttpRequestMessage CreateJsonPostRequest(
        Uri endpointUri,
        ChatCompletionsRequestPayload payload,
        string apiKey)
    {
        string jsonBody = JsonSerializer.Serialize(payload, SerializerOptions);
        HttpRequestMessage request = new(HttpMethod.Post, endpointUri)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        return request;
    }

    private static bool TryResolveEndpointUri(string? baseUrl, out Uri? endpointUri)
    {
        try
        {
            endpointUri = ResolveChatCompletionsUri(baseUrl);
            return true;
        }
        catch (ArgumentException)
        {
            endpointUri = null;
            return false;
        }
    }

    private sealed record ChatCompletionsRequestPayload(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] IReadOnlyList<ChatMessagePayload> Messages,
        [property: JsonPropertyName("response_format")] ResponseFormatPayload? ResponseFormat,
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
}
