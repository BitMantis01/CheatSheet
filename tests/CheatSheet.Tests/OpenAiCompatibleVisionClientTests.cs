using System.Net;
using System.Text;
using System.Text.Json;
using CheatSheet.Core.Clients;
using CheatSheet.Core.Models;
using Xunit;

namespace CheatSheet.Tests;

public sealed class OpenAiCompatibleVisionClientTests
{
    private static readonly byte[] SamplePngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private const string ValidResponseJson = """
    {
      "choices": [
        {
          "finish_reason": "stop",
          "message": {
            "role": "assistant",
            "content": "{\"finalAnswer\":\"42\",\"explanation\":\"6 × 7 = 42\"}"
          }
        }
      ]
    }
    """;

    [Theory]
    [InlineData("https://api.openai.com/v1", "https://api.openai.com/v1/chat/completions")]
    [InlineData("https://api.openai.com/v1/", "https://api.openai.com/v1/chat/completions")]
    [InlineData("https://api.groq.com/openai/v1/chat/completions", "https://api.groq.com/openai/v1/chat/completions")]
    [InlineData("http://localhost:11434/v1/", "http://localhost:11434/v1/chat/completions")]
    [InlineData("http://127.0.0.1:1234/v1/chat/completions/", "http://127.0.0.1:1234/v1/chat/completions")]
    public void ResolveChatCompletionsUri_NormalizesValidUrls(string baseUrl, string expected)
    {
        Uri resolved = OpenAiCompatibleVisionClient.ResolveChatCompletionsUri(baseUrl);

        Assert.Equal(expected, resolved.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-url")]
    [InlineData("ftp://example.com/v1")]
    public void ResolveChatCompletionsUri_RejectsInvalidUrls(string? baseUrl)
    {
        Assert.Throws<ArgumentException>(() => OpenAiCompatibleVisionClient.ResolveChatCompletionsUri(baseUrl));
    }

    [Fact]
    public async Task SolveAsync_RemoteEndpointWithApiKey_SendsBearerHeaderAndMultimodalPayload()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            capturedRequest = request;
            capturedBody = await request.Content!.ReadAsStringAsync();
            return CreateJsonResponse(HttpStatusCode.OK, ValidResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using OpenAiCompatibleVisionClient client = new(httpClient);

        AppSettings settings = new()
        {
            OpenAiCompatibleBaseUrl = "https://api.groq.com/openai/v1",
            PromptMode = PromptMode.Translate,
            TranslateTargetLanguage = "French"
        };

        Assert.Equal(AiProvider.OpenAiCompatible, client.Provider);

        SolverResult result = await client.SolveAsync(
            SamplePngBytes,
            "meta-llama/llama-4-scout-17b-16e-instruct",
            settings,
            "gsk-secret");

        Assert.True(result.IsSuccess);
        Assert.Equal("42", result.FinalAnswer);
        Assert.Equal("meta-llama/llama-4-scout-17b-16e-instruct", result.ModelUsed);
        Assert.Equal("https://api.groq.com/openai/v1/chat/completions", capturedRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer", capturedRequest.Headers.Authorization!.Scheme);
        Assert.Equal("gsk-secret", capturedRequest.Headers.Authorization.Parameter);

        using JsonDocument body = JsonDocument.Parse(capturedBody!);
        JsonElement root = body.RootElement;
        Assert.Equal("meta-llama/llama-4-scout-17b-16e-instruct", root.GetProperty("model").GetString());
        Assert.Equal(4096, root.GetProperty("max_tokens").GetInt32());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal("json_object", root.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Contains("French", root.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.Equal(
            $"data:image/png;base64,{Convert.ToBase64String(SamplePngBytes)}",
            root.GetProperty("messages")[1].GetProperty("content")[1].GetProperty("image_url").GetProperty("url").GetString());
    }

    [Fact]
    public async Task SolveAsync_LocalEndpointWithoutApiKey_SucceedsWithoutAuthorizationHeader()
    {
        HttpRequestMessage? capturedRequest = null;
        StubHttpMessageHandler handler = new((request, _) =>
        {
            capturedRequest = request;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, ValidResponseJson));
        });

        using HttpClient httpClient = new(handler);
        using OpenAiCompatibleVisionClient client = new(httpClient);
        AppSettings settings = new() { OpenAiCompatibleBaseUrl = "http://localhost:11434/v1" };

        SolverResult result = await client.SolveAsync(SamplePngBytes, "gemma3:12b", settings, string.Empty);

        Assert.True(result.IsSuccess);
        Assert.Equal("42", result.FinalAnswer);
        Assert.Equal("gemma3:12b", result.ModelUsed);
        Assert.Null(capturedRequest!.Headers.Authorization);
        Assert.Equal("http://localhost:11434/v1/chat/completions", capturedRequest.RequestUri!.ToString());
    }

    [Fact]
    public async Task SolveAsync_RemoteEndpointWithoutApiKey_ReturnsMissingApiKeyWithoutNetworkCall()
    {
        int callCount = 0;
        StubHttpMessageHandler handler = new((_, _) =>
        {
            callCount++;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, ValidResponseJson));
        });

        using HttpClient httpClient = new(handler);
        using OpenAiCompatibleVisionClient client = new(httpClient);
        AppSettings settings = new() { OpenAiCompatibleBaseUrl = "https://api.openai.com/v1" };

        SolverResult result = await client.SolveAsync(SamplePngBytes, string.Empty, settings, "   ");

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.MissingApiKey, result.ErrorKind);
        Assert.Equal(AppSettings.DefaultOpenAiCompatibleModelName, result.ModelUsed);
        Assert.Equal(0, callCount);
    }

    [Fact]
    public async Task SolveAsync_PrimaryReturns400_RetriesOnceWithoutResponseFormatAndParsesFlexibleText()
    {
        const string plainTextResponse = """
        {
          "choices": [
            {
              "finish_reason": "stop",
              "message": {
                "role": "assistant",
                "content": "Plain answer from local model"
              }
            }
          ]
        }
        """;

        List<string> requestBodies = [];
        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            requestBodies.Add(await request.Content!.ReadAsStringAsync());
            return requestBodies.Count == 1
                ? CreateJsonResponse(HttpStatusCode.BadRequest, """{"error":{"message":"response_format not supported"}}""")
                : CreateJsonResponse(HttpStatusCode.OK, plainTextResponse);
        });

        using HttpClient httpClient = new(handler);
        using OpenAiCompatibleVisionClient client = new(httpClient);
        AppSettings settings = new() { OpenAiCompatibleBaseUrl = "http://127.0.0.1:11434/v1" };

        SolverResult result = await client.SolveAsync(SamplePngBytes, "qwen2.5vl:7b", settings, string.Empty);

        Assert.True(result.IsSuccess);
        Assert.Equal("Plain answer from local model", result.FinalAnswer);
        Assert.Equal("qwen2.5vl:7b", result.ModelUsed);
        Assert.Equal(2, requestBodies.Count);

        using JsonDocument firstBody = JsonDocument.Parse(requestBodies[0]);
        Assert.True(firstBody.RootElement.TryGetProperty("response_format", out _));
        using JsonDocument retryBody = JsonDocument.Parse(requestBodies[1]);
        Assert.False(retryBody.RootElement.TryGetProperty("response_format", out _));
    }

    [Fact]
    public async Task SolveAsync_PrimaryReturnsEmptyContent_RetriesOnceWithoutResponseFormat()
    {
        const string emptyResponse = """
        {
          "choices": [
            {
              "finish_reason": "stop",
              "message": { "role": "assistant", "content": "   " }
            }
          ]
        }
        """;

        List<string> requestBodies = [];
        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            requestBodies.Add(await request.Content!.ReadAsStringAsync());
            return CreateJsonResponse(HttpStatusCode.OK, requestBodies.Count == 1 ? emptyResponse : ValidResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using OpenAiCompatibleVisionClient client = new(httpClient);
        AppSettings settings = new() { OpenAiCompatibleBaseUrl = "http://localhost:11434/v1" };

        SolverResult result = await client.SolveAsync(SamplePngBytes, "gemma3:12b", settings, string.Empty);

        Assert.True(result.IsSuccess);
        Assert.Equal("42", result.FinalAnswer);
        Assert.Equal(2, requestBodies.Count);
        using JsonDocument retryBody = JsonDocument.Parse(requestBodies[1]);
        Assert.False(retryBody.RootElement.TryGetProperty("response_format", out _));
    }

    [Fact]
    public async Task TestConnectionAsync_ValidLocalEndpoint_ReturnsSuccessWithLatencyAndNoAuthHeader()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;
        StubHttpMessageHandler handler = new(async (request, _) =>
        {
            capturedRequest = request;
            capturedBody = await request.Content!.ReadAsStringAsync();
            await Task.Delay(5);
            return CreateJsonResponse(HttpStatusCode.OK, ValidResponseJson);
        });

        using HttpClient httpClient = new(handler);
        using OpenAiCompatibleVisionClient client = new(httpClient);
        AppSettings settings = new() { OpenAiCompatibleBaseUrl = "http://localhost:11434/v1" };

        ConnectionTestResult result = await client.TestConnectionAsync("gemma3:12b", settings, string.Empty);

        Assert.True(result.IsSuccess);
        Assert.Equal("gemma3:12b", result.ModelName);
        Assert.True(result.LatencyMs >= 0);
        Assert.Null(capturedRequest!.Headers.Authorization);

        using JsonDocument body = JsonDocument.Parse(capturedBody!);
        Assert.Equal(64, body.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.False(body.RootElement.TryGetProperty("response_format", out _));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "authentication failed")]
    [InlineData(HttpStatusCode.NotFound, "404")]
    [InlineData(HttpStatusCode.TooManyRequests, "rate limit")]
    public async Task TestConnectionAsync_HttpError_ReturnsFailureWithHelpfulMessage(
        HttpStatusCode statusCode,
        string expectedMessageFragment)
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(statusCode, """{"error":{"message":"rejected"}}""")));

        using HttpClient httpClient = new(handler);
        using OpenAiCompatibleVisionClient client = new(httpClient);
        AppSettings settings = new() { OpenAiCompatibleBaseUrl = "https://api.openai.com/v1" };

        ConnectionTestResult result = await client.TestConnectionAsync("gpt-4.1-mini", settings, "sk-key");

        Assert.False(result.IsSuccess);
        Assert.Equal("gpt-4.1-mini", result.ModelName);
        Assert.Contains(expectedMessageFragment, result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TestConnectionAsync_InvalidBaseUrl_ReturnsFailureWithoutNetworkCall()
    {
        int callCount = 0;
        StubHttpMessageHandler handler = new((_, _) =>
        {
            callCount++;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, ValidResponseJson));
        });

        using HttpClient httpClient = new(handler);
        using OpenAiCompatibleVisionClient client = new(httpClient);
        AppSettings settings = new() { OpenAiCompatibleBaseUrl = "invalid-url" };

        ConnectionTestResult result = await client.TestConnectionAsync("gpt-4.1-mini", settings, "sk-key");

        Assert.False(result.IsSuccess);
        Assert.Equal(0, callCount);
    }

    [Fact]
    public async Task Dispose_WithInjectedHttpClient_DoesNotDisposeInjectedClient()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, ValidResponseJson)));

        using HttpClient injectedClient = new(handler);
        OpenAiCompatibleVisionClient client = new(injectedClient);
        client.Dispose();

        using HttpResponseMessage followUp = await injectedClient.GetAsync("https://example.com");
        Assert.Equal(HttpStatusCode.OK, followUp.StatusCode);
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
}
