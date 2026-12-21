using System.Net;
using System.Text;
using System.Text.Json;
using CheatSheet.Core.Clients;
using CheatSheet.Core.Models;
using Xunit;

namespace CheatSheet.Tests;

public sealed class DeepSeekVisionClientTests
{
    private static readonly byte[] SamplePngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private const string ValidChatCompletionsResponseJson = """
    {
      "id": "chatcmpl_123",
      "choices": [
        {
          "index": 0,
          "message": {
            "role": "assistant",
            "content": "{\"finalAnswer\":\"39\",\"explanation\":\"7 × 5 = 35, then 4 + 35 = 39.\"}"
          }
        }
      ]
    }
    """;

    [Fact]
    public async Task SolveAsync_ValidRequest_SendsExpectedChatCompletionsPayloadAndBearerHeader()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            capturedRequest = request;
            capturedBody = await request.Content!.ReadAsStringAsync();
            return CreateJsonResponse(HttpStatusCode.OK, ValidChatCompletionsResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        Assert.Equal(AiProvider.DeepSeek, client.Provider);

        SolverResult result = await client.SolveAsync(
            SamplePngBytes,
            AppSettings.DefaultDeepSeekModelName,
            new AppSettings { ThinkingLevel = ThinkingLevel.Medium },
            "ds-secret-key");

        Assert.True(result.IsSuccess);
        Assert.Equal("39", result.FinalAnswer);
        Assert.Equal("7 × 5 = 35, then 4 + 35 = 39.", result.Explanation);
        Assert.Equal("deepseek-flash", result.ModelUsed);
        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Post, capturedRequest!.Method);
        Assert.Equal("https://api.deepseek.com/chat/completions", capturedRequest.RequestUri!.ToString());
        Assert.NotNull(capturedRequest.Headers.Authorization);
        Assert.Equal("Bearer", capturedRequest.Headers.Authorization!.Scheme);
        Assert.Equal("ds-secret-key", capturedRequest.Headers.Authorization.Parameter);

        using JsonDocument body = JsonDocument.Parse(capturedBody!);
        JsonElement root = body.RootElement;
        Assert.Equal("deepseek-flash", root.GetProperty("model").GetString());
        Assert.Equal(8192, root.GetProperty("max_tokens").GetInt32());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal("json_object", root.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Equal("enabled", root.GetProperty("thinking").GetProperty("type").GetString());
        Assert.Equal("medium", root.GetProperty("reasoning_effort").GetString());

        JsonElement messages = root.GetProperty("messages");
        Assert.Equal(2, messages.GetArrayLength());

        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        string systemContent = messages[0].GetProperty("content").GetString()!;
        Assert.Contains("JSON", systemContent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("finalAnswer", systemContent, StringComparison.Ordinal);
        Assert.Contains("explanation", systemContent, StringComparison.Ordinal);

        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        JsonElement userContent = messages[1].GetProperty("content");
        Assert.Equal(2, userContent.GetArrayLength());
        Assert.Equal("text", userContent[0].GetProperty("type").GetString());
        Assert.False(string.IsNullOrWhiteSpace(userContent[0].GetProperty("text").GetString()));
        Assert.Equal("image_url", userContent[1].GetProperty("type").GetString());
        Assert.Equal(
            $"data:image/png;base64,{Convert.ToBase64String(SamplePngBytes)}",
            userContent[1].GetProperty("image_url").GetProperty("url").GetString());
    }

    [Theory]
    [InlineData(ThinkingLevel.Low, "low", 8192)]
    [InlineData(ThinkingLevel.Medium, "medium", 8192)]
    [InlineData(ThinkingLevel.High, "high", 16384)]
    public async Task SolveAsync_ThinkingLevelSetting_SerializesReasoningEffortAndMaxTokens(
        ThinkingLevel level,
        string expectedEffort,
        int expectedMaxTokens)
    {
        string? capturedBody = null;
        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            capturedBody = await request.Content!.ReadAsStringAsync();
            return CreateJsonResponse(HttpStatusCode.OK, ValidChatCompletionsResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = level }, "key");

        using JsonDocument body = JsonDocument.Parse(capturedBody!);
        Assert.Equal(expectedEffort, body.RootElement.GetProperty("reasoning_effort").GetString());
        Assert.Equal(expectedMaxTokens, body.RootElement.GetProperty("max_tokens").GetInt32());
    }

    [Fact]
    public async Task SolveAsync_PrimaryReturnsWhitespaceContent_RetriesWithoutThinkingOrResponseFormatAndSucceeds()
    {
        const string whitespaceResponse = """
        {
          "choices": [
            {
              "finish_reason": "stop",
              "message": {
                "role": "assistant",
                "content": "   "
              }
            }
          ]
        }
        """;

        List<string> requestBodies = [];
        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            requestBodies.Add(await request.Content!.ReadAsStringAsync());
            string responseJson = requestBodies.Count == 1
                ? whitespaceResponse
                : ValidChatCompletionsResponseJson;
            return CreateJsonResponse(HttpStatusCode.OK, responseJson);
        });

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.True(result.IsSuccess);
        Assert.Equal("39", result.FinalAnswer);
        Assert.Equal("7 × 5 = 35, then 4 + 35 = 39.", result.Explanation);
        Assert.Equal("deepseek-flash", result.ModelUsed);
        Assert.Equal(2, requestBodies.Count);

        using JsonDocument firstBody = JsonDocument.Parse(requestBodies[0]);
        Assert.Equal("enabled", firstBody.RootElement.GetProperty("thinking").GetProperty("type").GetString());
        Assert.Equal("json_object", firstBody.RootElement.GetProperty("response_format").GetProperty("type").GetString());

        using JsonDocument retryBody = JsonDocument.Parse(requestBodies[1]);
        Assert.Equal("disabled", retryBody.RootElement.GetProperty("thinking").GetProperty("type").GetString());
        Assert.False(retryBody.RootElement.TryGetProperty("response_format", out _));
        Assert.False(retryBody.RootElement.TryGetProperty("reasoning_effort", out _));
    }

    [Fact]
    public async Task SolveAsync_PrimaryExhaustsMaxTokensWithReasoningContent_RetriesAndParsesLabeledPlainText()
    {
        const string lengthExhaustedResponse = """
        {
          "choices": [
            {
              "finish_reason": "length",
              "message": {
                "role": "assistant",
                "reasoning_content": "Let me calculate 6 times 7 carefully...",
                "content": ""
              }
            }
          ]
        }
        """;

        const string labeledPlainTextRetry = """
        {
          "choices": [
            {
              "finish_reason": "stop",
              "message": {
                "role": "assistant",
                "content": "Final Answer: 42\nExplanation: 6 × 7 = 42"
              }
            }
          ]
        }
        """;

        int callCount = 0;
        StubHttpMessageHandler handler = new((_, _) =>
        {
            callCount++;
            string responseJson = callCount == 1 ? lengthExhaustedResponse : labeledPlainTextRetry;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, responseJson));
        });

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.True(result.IsSuccess);
        Assert.Equal("42", result.FinalAnswer);
        Assert.Equal("6 × 7 = 42", result.Explanation);
        Assert.Equal("deepseek-flash", result.ModelUsed);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task SolveAsync_PrimaryEmptyAndRetryReturnsUnlabeledPlainText_SucceedsWithPlainText()
    {
        const string emptyResponse = """
        {
          "choices": [
            {
              "finish_reason": "length",
              "message": {
                "role": "assistant",
                "content": ""
              }
            }
          ]
        }
        """;

        const string plainTextRetry = """
        {
          "choices": [
            {
              "finish_reason": "stop",
              "message": {
                "role": "assistant",
                "content": "42"
              }
            }
          ]
        }
        """;

        int callCount = 0;
        StubHttpMessageHandler handler = new((_, _) =>
        {
            callCount++;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, callCount == 1 ? emptyResponse : plainTextRetry));
        });

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.True(result.IsSuccess);
        Assert.Equal("42", result.FinalAnswer);
        Assert.Equal(string.Empty, result.Explanation);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task SolveAsync_RetryAlsoReturnsEmptyContent_IncludesFinishReasonAndReasoningStatusInError()
    {
        const string primaryEmpty = """
        {
          "choices": [
            {
              "finish_reason": "length",
              "message": {
                "role": "assistant",
                "reasoning_content": "Long chain of thought that hit the limit",
                "content": ""
              }
            }
          ]
        }
        """;

        const string retryEmpty = """
        {
          "choices": [
            {
              "finish_reason": "stop",
              "message": {
                "role": "assistant",
                "content": "   "
              }
            }
          ]
        }
        """;

        int callCount = 0;
        StubHttpMessageHandler handler = new((_, _) =>
        {
            callCount++;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, callCount == 1 ? primaryEmpty : retryEmpty));
        });

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.InvalidResponse, result.ErrorKind);
        Assert.Equal("deepseek-flash", result.ModelUsed);
        Assert.Contains("finish_reason: stop", result.ErrorMessage);
        Assert.Contains("initial finish_reason: length", result.ErrorMessage);
        Assert.Contains("reasoning_content: non-empty", result.ErrorMessage);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task SolveAsync_PerAttemptTimeoutExpires_ReturnsTimeoutFailure()
    {
        StubHttpMessageHandler handler = new(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            return CreateJsonResponse(HttpStatusCode.OK, ValidChatCompletionsResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient, TimeSpan.FromMilliseconds(50));

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.Timeout, result.ErrorKind);
        Assert.Equal("deepseek-flash", result.ModelUsed);
    }

    [Fact]
    public async Task SolveAsync_CodeFenceWrappedJsonContent_StripsFencesAndParses()
    {
        const string fencedResponse = """
        {
          "choices": [
            {
              "message": {
                "role": "assistant",
                "content": "```json\n{\"finalAnswer\": \"√2\", \"explanation\": \"√(1² + 1²) = √2\"}\n```"
              }
            }
          ]
        }
        """;

        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, fencedResponse)));

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.True(result.IsSuccess);
        Assert.Equal("√2", result.FinalAnswer);
        Assert.Equal("√(1² + 1²) = √2", result.Explanation);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"not json\"}}]}")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"{\\\"explanation\\\":\\\"missing answer\\\"}\"}}]}")]
    public async Task SolveAsync_MalformedOrIncompleteResponse_ReturnsInvalidResponse(string responseJson)
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, responseJson)));

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.InvalidResponse, result.ErrorKind);
        Assert.Equal("deepseek-flash", result.ModelUsed);
    }

    [Fact]
    public async Task SolveAsync_EmptyApiKey_ReturnsMissingApiKeyWithoutNetworkCall()
    {
        int callCount = 0;
        StubHttpMessageHandler handler = new((_, _) =>
        {
            callCount++;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, ValidChatCompletionsResponseJson));
        });

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, string.Empty, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "   ");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.MissingApiKey, result.ErrorKind);
        Assert.Equal("deepseek-flash", result.ModelUsed);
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
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(expectedErrorKind, result.ErrorKind);
        Assert.Equal("deepseek-flash", result.ModelUsed);
    }

    [Fact]
    public async Task SolveAsync_ServiceUnavailable503_ReturnsServiceUnavailableWithModelUsedAndReportsProgress()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.ServiceUnavailable, string.Empty)));

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);
        List<string> reportedModels = [];
        DirectProgress<string> progress = new(reportedModels.Add);

        SolverResult result = await client.SolveAsync(
            SamplePngBytes,
            AppSettings.DefaultDeepSeekModelName,
            new AppSettings { ThinkingLevel = ThinkingLevel.Low },
            "key",
            CancellationToken.None,
            progress);

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.ServiceUnavailable, result.ErrorKind);
        Assert.Equal("deepseek-flash", result.ModelUsed);
        Assert.Contains("503", result.ErrorMessage);
        Assert.Equal(["deepseek-flash"], reportedModels);
    }

    [Fact]
    public async Task SolveAsync_UnexpectedServerError_IncludesConciseApiErrorDetail()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(
                HttpStatusCode.InternalServerError,
                """{"error":{"message":"DeepSeek backend overloaded"}}""")));

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.ServiceUnavailable, result.ErrorKind);
        Assert.Equal("deepseek-flash", result.ModelUsed);
        Assert.Contains("500", result.ErrorMessage);
        Assert.Contains("DeepSeek backend overloaded", result.ErrorMessage);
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
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(
            SamplePngBytes,
            AppSettings.DefaultDeepSeekModelName,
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
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.Timeout, result.ErrorKind);
    }

    [Fact]
    public async Task SolveAsync_HttpRequestException_ReturnsNetworkErrorFailure()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            throw new HttpRequestException("No network route"));

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        SolverResult result = await client.SolveAsync(SamplePngBytes, AppSettings.DefaultDeepSeekModelName, new AppSettings { ThinkingLevel = ThinkingLevel.Low }, "key");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.NetworkError, result.ErrorKind);
    }

    [Fact]
    public async Task Dispose_WithInjectedHttpClient_DoesNotDisposeInjectedClient()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, ValidChatCompletionsResponseJson)));

        using HttpClient injectedClient = new(handler);
        DeepSeekVisionClient client = new(injectedClient);
        client.Dispose();

        using HttpResponseMessage followUpResponse = await injectedClient.GetAsync("https://example.com");
        Assert.Equal(HttpStatusCode.OK, followUpResponse.StatusCode);
    }

    [Fact]
    public async Task TestConnectionAsync_ValidKey_SendsMinimalPingAndReturnsSuccess()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;
        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            capturedRequest = request;
            capturedBody = await request.Content!.ReadAsStringAsync();
            return CreateJsonResponse(HttpStatusCode.OK, ValidChatCompletionsResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        ConnectionTestResult result = await client.TestConnectionAsync("deepseek-flash", new AppSettings(), "ds-key");

        Assert.True(result.IsSuccess);
        Assert.Equal("deepseek-flash", result.ModelName);
        Assert.True(result.LatencyMs >= 0);
        Assert.Equal("Bearer", capturedRequest!.Headers.Authorization!.Scheme);
        Assert.Equal("ds-key", capturedRequest.Headers.Authorization.Parameter);

        using JsonDocument body = JsonDocument.Parse(capturedBody!);
        Assert.Equal(64, body.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.Equal("disabled", body.RootElement.GetProperty("thinking").GetProperty("type").GetString());
    }

    [Fact]
    public async Task TestConnectionAsync_MissingKey_ReturnsFailureWithoutNetworkCall()
    {
        int callCount = 0;
        StubHttpMessageHandler handler = new((_, _) =>
        {
            callCount++;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, ValidChatCompletionsResponseJson));
        });

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        ConnectionTestResult result = await client.TestConnectionAsync("deepseek-flash", new AppSettings(), string.Empty);

        Assert.False(result.IsSuccess);
        Assert.Equal(0, callCount);
    }

    [Fact]
    public async Task TestConnectionAsync_Http404_ReturnsFailureWith404Message()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.NotFound, """{"error":{"message":"model not found"}}""")));

        using HttpClient httpClient = new(handler);
        using DeepSeekVisionClient client = new(httpClient);

        ConnectionTestResult result = await client.TestConnectionAsync("missing-model", new AppSettings(), "ds-key");

        Assert.False(result.IsSuccess);
        Assert.Contains("404", result.Message, StringComparison.OrdinalIgnoreCase);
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
