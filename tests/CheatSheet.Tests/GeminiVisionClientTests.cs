using System.Net;
using System.Text;
using System.Text.Json;
using CheatSheet.Core.Clients;
using CheatSheet.Core.Models;
using Xunit;

namespace CheatSheet.Tests;

public sealed class GeminiVisionClientTests
{
    private static readonly byte[] SamplePngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private const string ValidInteractionResponseJson = """
    {
      "steps": [
        {
          "type": "model_output",
          "content": [
            {
              "type": "text",
              "text": "{\"finalAnswer\":\"39\",\"explanation\":\"7 × 5 = 35, then 4 + 35 = 39.\"}"
            }
          ]
        }
      ]
    }
    """;

    [Fact]
    public async Task SolveAsync_ValidRequest_SendsExpectedInteractionsPayloadAndHeaders()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            capturedRequest = request;
            capturedBody = await request.Content!.ReadAsStringAsync();
            return CreateJsonResponse(HttpStatusCode.OK, ValidInteractionResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        Assert.Equal(AiProvider.Gemini, client.Provider);

        SolverResult result = await client.SolveAsync(
            SamplePngBytes,
            "gemini-4-hydrogen",
            new AppSettings { ThinkingLevel = ThinkingLevel.Medium },
            "test-api-key-123");

        Assert.True(result.IsSuccess);
        Assert.Equal("39", result.FinalAnswer);
        Assert.Equal("gemini-4-hydrogen", result.ModelUsed);
        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Post, capturedRequest!.Method);
        Assert.Equal("https://generativelanguage.googleapis.com/v1/interactions", capturedRequest.RequestUri!.ToString());
        Assert.DoesNotContain("test-api-key-123", capturedRequest.RequestUri.ToString());
        Assert.True(capturedRequest.Headers.TryGetValues("x-goog-api-key", out IEnumerable<string>? keyValues));
        Assert.Equal("test-api-key-123", Assert.Single(keyValues!));

        using JsonDocument body = JsonDocument.Parse(capturedBody!);
        JsonElement root = body.RootElement;
        Assert.Equal("gemini-4-hydrogen", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("store").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("system_instruction").GetString()));

        JsonElement input = root.GetProperty("input");
        Assert.Equal(2, input.GetArrayLength());
        Assert.Equal("text", input[0].GetProperty("type").GetString());
        Assert.False(string.IsNullOrWhiteSpace(input[0].GetProperty("text").GetString()));
        Assert.Equal("image", input[1].GetProperty("type").GetString());
        Assert.Equal("image/png", input[1].GetProperty("mime_type").GetString());
        Assert.Equal(Convert.ToBase64String(SamplePngBytes), input[1].GetProperty("data").GetString());

        JsonElement generationConfig = root.GetProperty("generation_config");
        Assert.Equal("medium", generationConfig.GetProperty("thinking_level").GetString());
        Assert.False(generationConfig.TryGetProperty("temperature", out _));
        Assert.False(generationConfig.TryGetProperty("top_p", out _));
        Assert.False(generationConfig.TryGetProperty("top_k", out _));

        JsonElement responseFormat = root.GetProperty("response_format");
        Assert.Equal("text", responseFormat.GetProperty("type").GetString());
        Assert.Equal("application/json", responseFormat.GetProperty("mime_type").GetString());
        JsonElement schema = responseFormat.GetProperty("schema");
        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.Equal("string", schema.GetProperty("properties").GetProperty("finalAnswer").GetProperty("type").GetString());
        Assert.Equal("string", schema.GetProperty("properties").GetProperty("explanation").GetProperty("type").GetString());
        string[] requiredFields = schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Equal(["finalAnswer", "explanation"], requiredFields);
    }

    [Theory]
    [InlineData(ThinkingLevel.Low, "low")]
    [InlineData(ThinkingLevel.Medium, "medium")]
    [InlineData(ThinkingLevel.High, "high")]
    public async Task SolveAsync_ThinkingLevelSetting_SerializesLowercaseValue(
        ThinkingLevel level,
        string expectedValue)
    {
        string? capturedBody = null;
        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            capturedBody = await request.Content!.ReadAsStringAsync();
            return CreateJsonResponse(HttpStatusCode.OK, ValidInteractionResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        await client.SolveAsync(SamplePngBytes, AppSettings.DefaultModelName, new AppSettings { ThinkingLevel = level }, "key");

        using JsonDocument body = JsonDocument.Parse(capturedBody!);
        Assert.Equal(expectedValue, body.RootElement.GetProperty("generation_config").GetProperty("thinking_level").GetString());
    }

    [Fact]
    public async Task SolveAsync_EmptyApiKey_ReturnsMissingApiKeyWithoutNetworkCall()
    {
        int callCount = 0;
        StubHttpMessageHandler handler = new((_, _) =>
        {
            callCount++;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, ValidInteractionResponseJson));
        });

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, string.Empty, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "   ");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.MissingApiKey, result.ErrorKind);
        Assert.Equal(AppSettings.DefaultModelName, result.ModelUsed);
        Assert.Equal(0, callCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, SolverErrorKind.AuthenticationFailed)]
    [InlineData(HttpStatusCode.Forbidden, SolverErrorKind.AuthenticationFailed)]
    [InlineData(HttpStatusCode.TooManyRequests, SolverErrorKind.RateLimited)]
    [InlineData(HttpStatusCode.RequestTimeout, SolverErrorKind.Timeout)]
    [InlineData(HttpStatusCode.InternalServerError, SolverErrorKind.ServiceUnavailable)]
    [InlineData(HttpStatusCode.BadGateway, SolverErrorKind.ServiceUnavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, SolverErrorKind.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout, SolverErrorKind.ServiceUnavailable)]
    [InlineData(HttpStatusCode.BadRequest, SolverErrorKind.Unknown)]
    public async Task SolveAsync_HttpErrorStatus_MapsToExpectedSolverErrorKind(
        HttpStatusCode statusCode,
        SolverErrorKind expectedErrorKind)
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(statusCode, """{"error":{"message":"API rejected request"}}""")));

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(expectedErrorKind, result.ErrorKind);
        Assert.Equal(AppSettings.DefaultModelName, result.ModelUsed);
    }

    [Fact]
    public async Task SolveAsync_ServiceUnavailable503_ReturnsServiceUnavailableWithClearMessageAndReportsProgress()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.ServiceUnavailable, string.Empty)));

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);
        List<string> reportedModels = [];
        DirectProgress<string> progress = new(reportedModels.Add);

        SolverResult result = await client.SolveAsync(
            SamplePngBytes,
            "gemini-3.5-flash-lite",
            new AppSettings { ThinkingLevel = ThinkingLevel.Low },
            "key",
            CancellationToken.None,
            progress);

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.ServiceUnavailable, result.ErrorKind);
        Assert.Equal("gemini-3.5-flash-lite", result.ModelUsed);
        Assert.Contains("503", result.ErrorMessage);
        Assert.Contains("High demand", result.ErrorMessage);
        Assert.Equal(["gemini-3.5-flash-lite"], reportedModels);
    }

    [Fact]
    public async Task SolveAsync_UnexpectedServerError_IncludesConciseApiErrorDetail()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(
                HttpStatusCode.InternalServerError,
                """{"error":{"message":"Model backend temporarily unavailable"}}""")));

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.ServiceUnavailable, result.ErrorKind);
        Assert.Equal(AppSettings.DefaultModelName, result.ModelUsed);
        Assert.Contains("500", result.ErrorMessage);
        Assert.Contains("Model backend temporarily unavailable", result.ErrorMessage);
    }

    [Fact]
    public async Task SolveAsync_CallerCancelled_ReturnsCancelledFailure()
    {
        using CancellationTokenSource cts = new();
        StubHttpMessageHandler handler = new((_, token) =>
        {
            cts.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(token);
        });

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(
            SamplePngBytes,
            AppSettings.DefaultModelName,
            new AppSettings { ThinkingLevel = ThinkingLevel.Low },
            "key",
            cts.Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.Cancelled, result.ErrorKind);
    }

    [Fact]
    public async Task SolveAsync_HttpClientTimeout_ReturnsTimeoutFailure()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            throw new TaskCanceledException("The request timed out."));

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.Timeout, result.ErrorKind);
    }

    [Fact]
    public async Task SolveAsync_PerAttemptTimeoutExpires_ReturnsTimeoutFailure()
    {
        StubHttpMessageHandler handler = new(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            return CreateJsonResponse(HttpStatusCode.OK, ValidInteractionResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient, TimeSpan.FromMilliseconds(50));

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.Timeout, result.ErrorKind);
        Assert.Equal(AppSettings.DefaultModelName, result.ModelUsed);
    }

    [Fact]
    public async Task SolveAsync_HttpRequestException_ReturnsNetworkErrorFailure()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            throw new HttpRequestException("No network route"));

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.NetworkError, result.ErrorKind);
    }

    [Fact]
    public async Task Dispose_WithInjectedHttpClient_DoesNotDisposeInjectedClient()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, ValidInteractionResponseJson)));

        using HttpClient injectedClient = new(handler);
        GeminiVisionClient client = new(injectedClient);
        client.Dispose();

        using HttpResponseMessage followUpResponse = await injectedClient.GetAsync("https://example.com");
        Assert.Equal(HttpStatusCode.OK, followUpResponse.StatusCode);
    }

    [Fact]
    public async Task TestConnectionAsync_ValidKey_ReturnsSuccessWithLatency()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;
        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            capturedRequest = request;
            capturedBody = await request.Content!.ReadAsStringAsync();
            return CreateJsonResponse(HttpStatusCode.OK, ValidInteractionResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        ConnectionTestResult result = await client.TestConnectionAsync("gemini-4-hydrogen", new AppSettings(), "test-key");

        Assert.True(result.IsSuccess);
        Assert.Equal("gemini-4-hydrogen", result.ModelName);
        Assert.True(result.LatencyMs >= 0);
        Assert.True(capturedRequest!.Headers.TryGetValues("x-goog-api-key", out IEnumerable<string>? keyValues));
        Assert.Equal("test-key", Assert.Single(keyValues!));

        using JsonDocument body = JsonDocument.Parse(capturedBody!);
        Assert.Equal("gemini-4-hydrogen", body.RootElement.GetProperty("model").GetString());
        Assert.Equal(1, body.RootElement.GetProperty("input").GetArrayLength());
    }

    [Fact]
    public async Task TestConnectionAsync_EmptyApiKey_ReturnsFailureWithoutNetworkCall()
    {
        int callCount = 0;
        StubHttpMessageHandler handler = new((_, _) =>
        {
            callCount++;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, ValidInteractionResponseJson));
        });

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        ConnectionTestResult result = await client.TestConnectionAsync("gemini-4-hydrogen", new AppSettings(), "  ");

        Assert.False(result.IsSuccess);
        Assert.Equal(0, callCount);
    }

    [Fact]
    public async Task TestConnectionAsync_Unauthorized_ReturnsFailureWithAuthMessage()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.Unauthorized, """{"error":{"message":"Invalid key"}}""")));

        using HttpClient httpClient = new(handler);
        using GeminiVisionClient client = new(httpClient);

        ConnectionTestResult result = await client.TestConnectionAsync("gemini-4-hydrogen", new AppSettings(), "bad-key");

        Assert.False(result.IsSuccess);
        Assert.Contains("authentication failed", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static HttpResponseMessage CreateJsonResponse(HttpStatusCode statusCode, string json) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class DirectProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }
}
