using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;

namespace CheatSheet.Core.Clients;

public sealed class GeminiVisionClient : IProviderVisionClient, IDisposable
{
    private const string InteractionsEndpointUrl = "https://generativelanguage.googleapis.com/v1/interactions";
    private const string ApiKeyHeaderName = "x-goog-api-key";
    private const string ConnectionPingPrompt =
        "Reply with JSON: {\"finalAnswer\":\"OK\",\"explanation\":\"Connected.\"}";

    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly ResponseFormatPayload StructuredResponseFormat = new(
        Type: "text",
        MimeType: "application/json",
        Schema: new ResponseSchemaPayload(
            Type: "object",
            Properties: new ResponseSchemaProperties(
                FinalAnswer: new SchemaPropertyPayload("string"),
                Explanation: new SchemaPropertyPayload("string")),
            Required: ["finalAnswer", "explanation"]));

    private readonly HttpClient _httpClient;
    private readonly IDisposable? _ownedHttpClient;
    private readonly TimeSpan _requestTimeout;
    private bool _disposed;

    public GeminiVisionClient()
    {
        // Use InfiniteTimeSpan on HttpClient so each call enforces its own independent linked timeout token.
        HttpClient client = new()
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        _httpClient = client;
        _ownedHttpClient = client;
        _requestTimeout = DefaultRequestTimeout;
    }

    public GeminiVisionClient(HttpClient httpClient)
        : this(httpClient, DefaultRequestTimeout)
    {
    }

    internal GeminiVisionClient(HttpClient httpClient, TimeSpan requestTimeout)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        if (requestTimeout <= TimeSpan.Zero && requestTimeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout), "Timeout must be positive or InfiniteTimeSpan.");
        }

        _httpClient = httpClient;
        _requestTimeout = requestTimeout;
    }

    public AiProvider Provider => AiProvider.Gemini;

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
                "Gemini API key is missing. Open Settings to configure your API key.",
                resolvedModel);
        }

        if (pngImageBytes is null || pngImageBytes.Length == 0)
        {
            return SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The captured image was empty.",
                resolvedModel);
        }

        using HttpRequestMessage request = CreateInteractionRequest(pngImageBytes, resolvedModel, settings, apiKey.Trim());
        activeModelProgress?.Report(resolvedModel);

        return await VisionClientHelper.SendAndParseAsync(
            _httpClient,
            request,
            "Gemini",
            resolvedModel,
            GeminiResponseParser.ParseInteractionResponse,
            cancellationToken,
            _requestTimeout).ConfigureAwait(false);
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
                "Gemini API key is missing. Enter your API key to test the connection.");
        }

        using HttpRequestMessage request = CreatePingRequest(resolvedModel, apiKey.Trim());
        Stopwatch stopwatch = Stopwatch.StartNew();

        VisionClientHelper.HttpCallOutcome outcome = await VisionClientHelper.SendAsync(
            _httpClient,
            request,
            "Gemini",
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
            ? AppSettings.DefaultModelName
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

    private static HttpRequestMessage CreateInteractionRequest(
        byte[] pngImageBytes,
        string modelName,
        AppSettings settings,
        string apiKey)
    {
        InteractionRequestPayload payload = new(
            Model: modelName,
            Store: false,
            SystemInstruction: PromptInstructionBuilder.BuildGeminiSystemInstruction(settings),
            Input:
            [
                InputPartPayload.FromText(PromptInstructionBuilder.BuildUserPrompt(settings)),
                InputPartPayload.FromPngImage(Convert.ToBase64String(pngImageBytes))
            ],
            GenerationConfig: new GenerationConfigPayload(VisionClientHelper.FormatThinkingLevel(settings.ThinkingLevel)),
            ResponseFormat: StructuredResponseFormat);

        return CreateJsonPostRequest(payload, apiKey);
    }

    private static HttpRequestMessage CreatePingRequest(string modelName, string apiKey)
    {
        InteractionRequestPayload payload = new(
            Model: modelName,
            Store: false,
            SystemInstruction: null,
            Input:
            [
                InputPartPayload.FromText(ConnectionPingPrompt)
            ],
            GenerationConfig: new GenerationConfigPayload(VisionClientHelper.FormatThinkingLevel(ThinkingLevel.Low)),
            ResponseFormat: null);

        return CreateJsonPostRequest(payload, apiKey);
    }

    private static HttpRequestMessage CreateJsonPostRequest(InteractionRequestPayload payload, string apiKey)
    {
        string jsonBody = JsonSerializer.Serialize(payload, SerializerOptions);

        HttpRequestMessage request = new(HttpMethod.Post, InteractionsEndpointUrl)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };

        request.Headers.Add(ApiKeyHeaderName, apiKey);
        return request;
    }

    private sealed record InteractionRequestPayload(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("store")] bool Store,
        [property: JsonPropertyName("system_instruction")] string? SystemInstruction,
        [property: JsonPropertyName("input")] IReadOnlyList<InputPartPayload> Input,
        [property: JsonPropertyName("generation_config")] GenerationConfigPayload GenerationConfig,
        [property: JsonPropertyName("response_format")] ResponseFormatPayload? ResponseFormat);

    private sealed record InputPartPayload(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("data")] string? Data,
        [property: JsonPropertyName("mime_type")] string? MimeType)
    {
        public static InputPartPayload FromText(string text) =>
            new(Type: "text", Text: text, Data: null, MimeType: null);

        public static InputPartPayload FromPngImage(string base64Data) =>
            new(Type: "image", Text: null, Data: base64Data, MimeType: "image/png");
    }

    private sealed record GenerationConfigPayload(
        [property: JsonPropertyName("thinking_level")] string ThinkingLevel);

    private sealed record ResponseFormatPayload(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("mime_type")] string MimeType,
        [property: JsonPropertyName("schema")] ResponseSchemaPayload Schema);

    private sealed record ResponseSchemaPayload(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("properties")] ResponseSchemaProperties Properties,
        [property: JsonPropertyName("required")] IReadOnlyList<string> Required);

    private sealed record ResponseSchemaProperties(
        [property: JsonPropertyName("finalAnswer")] SchemaPropertyPayload FinalAnswer,
        [property: JsonPropertyName("explanation")] SchemaPropertyPayload Explanation);

    private sealed record SchemaPropertyPayload(
        [property: JsonPropertyName("type")] string Type);
}
