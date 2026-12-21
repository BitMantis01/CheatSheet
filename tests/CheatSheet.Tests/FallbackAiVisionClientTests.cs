using System.Net;
using System.Text;
using CheatSheet.Core.Clients;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class FallbackAiVisionClientTests
{
    private static readonly byte[] SamplePngBytes = [0x89, 0x50, 0x4E, 0x47];

    [Fact]
    public async Task SolveAsync_PrimarySucceeds_SkipsFallbackClientAndLogsInfo()
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (_, _, _) =>
            Task.FromResult(SolverResult.Success("42", "Primary solved", "gemini-4-hydrogen")));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (_, _, _) =>
            Task.FromResult(SolverResult.Success("99", "Fallback solved", "deepseek-flash")));
        StubProviderVisionClient openAi = CreateUnusedOpenAiClient();
        InMemoryAppLogger logger = new();
        FallbackAiVisionClient client = new(gemini, deepSeek, openAi, new FakeSecretProtector(), logger);

        AppSettings settings = new()
        {
            PrimaryProvider = AiProvider.Gemini,
            PrimaryModelName = "gemini-4-hydrogen",
            EnableFallback = true,
            FallbackProvider = AiProvider.DeepSeek,
            FallbackModelName = "deepseek-flash",
            EncryptedDeepSeekApiKey = "enc:ds-key"
        };

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "gemini-key");

        Assert.True(result.IsSuccess);
        Assert.False(result.UsedFallback);
        Assert.Equal("42", result.FinalAnswer);
        Assert.Equal(1, gemini.CallCount);
        Assert.Equal(0, deepSeek.CallCount);
        Assert.Contains(logger.GetEntries(), e => e.Level == AppLogLevel.Info && e.Message.Contains("gemini-4-hydrogen"));
    }

    [Theory]
    [InlineData(SolverErrorKind.ServiceUnavailable)]
    [InlineData(SolverErrorKind.RateLimited)]
    [InlineData(SolverErrorKind.NetworkError)]
    [InlineData(SolverErrorKind.Timeout)]
    [InlineData(SolverErrorKind.AuthenticationFailed)]
    [InlineData(SolverErrorKind.InvalidResponse)]
    [InlineData(SolverErrorKind.MissingApiKey)]
    [InlineData(SolverErrorKind.Unknown)]
    public async Task SolveAsync_GeminiPrimaryFailsWithRecoverableError_TriggersDeepSeekFallback(
        SolverErrorKind primaryErrorKind)
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (model, _, _) =>
            Task.FromResult(SolverResult.Failure(primaryErrorKind, "Primary failed", model)));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (model, _, _) =>
            Task.FromResult(SolverResult.Success("7", "Solved by DeepSeek", model)));
        StubProviderVisionClient openAi = CreateUnusedOpenAiClient();
        InMemoryAppLogger logger = new();
        FallbackAiVisionClient client = new(gemini, deepSeek, openAi, new FakeSecretProtector(), logger);

        AppSettings settings = new()
        {
            PrimaryProvider = AiProvider.Gemini,
            PrimaryModelName = "gemini-4-hydrogen",
            EnableFallback = true,
            FallbackProvider = AiProvider.DeepSeek,
            FallbackModelName = "deepseek-flash",
            EncryptedDeepSeekApiKey = "enc:ds-key"
        };

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "gemini-key");

        Assert.True(result.IsSuccess);
        Assert.True(result.UsedFallback);
        Assert.Equal("7", result.FinalAnswer);
        Assert.Equal("deepseek-flash (fallback)", result.ModelUsed);
        Assert.Equal(1, gemini.CallCount);
        Assert.Equal(1, deepSeek.CallCount);
        Assert.Equal("ds-key", deepSeek.LastApiKey);
        Assert.Equal("deepseek-flash", deepSeek.LastModelName);
        Assert.Contains(logger.GetEntries(), e => e.Level == AppLogLevel.Warning && e.Message.Contains("Falling back"));
    }

    [Fact]
    public async Task SolveAsync_DeepSeekPrimaryFails_TriggersGeminiFallback()
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (model, _, _) =>
            Task.FromResult(SolverResult.Success("15", "Solved by Gemini fallback", model)));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (model, _, progress) =>
        {
            progress?.Report(model);
            return Task.FromResult(SolverResult.Failure(SolverErrorKind.RateLimited, "429", model));
        });
        StubProviderVisionClient openAi = CreateUnusedOpenAiClient();
        InMemoryAppLogger logger = new();
        FallbackAiVisionClient client = new(gemini, deepSeek, openAi, new FakeSecretProtector(), logger);

        AppSettings settings = new()
        {
            PrimaryProvider = AiProvider.DeepSeek,
            PrimaryModelName = "deepseek-flash",
            EnableFallback = true,
            FallbackProvider = AiProvider.Gemini,
            FallbackModelName = "gemini-4-hydrogen",
            EncryptedApiKey = "enc:gemini-key",
            EncryptedDeepSeekApiKey = "enc:ds-key"
        };

        List<string> reportedModels = [];
        DirectProgress<string> progress = new(reportedModels.Add);

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "ds-key", CancellationToken.None, progress);

        Assert.True(result.IsSuccess);
        Assert.True(result.UsedFallback);
        Assert.Equal("15", result.FinalAnswer);
        Assert.Equal("gemini-4-hydrogen (fallback)", result.ModelUsed);
        Assert.Equal(["deepseek-flash", "gemini-4-hydrogen (fallback)"], reportedModels);
        Assert.Equal(1, deepSeek.CallCount);
        Assert.Equal("ds-key", deepSeek.LastApiKey);
        Assert.Equal(1, gemini.CallCount);
        Assert.Equal("gemini-key", gemini.LastApiKey);
        Assert.Equal("gemini-4-hydrogen", gemini.LastModelName);
        Assert.Contains(logger.GetEntries(), e => e.Level == AppLogLevel.Warning && e.Message.Contains("DeepSeek"));
        Assert.Contains(logger.GetEntries(), e => e.Level == AppLogLevel.Info && e.Message.Contains("Fallback succeeded"));
    }

    [Fact]
    public async Task SolveAsync_SameProviderGeminiHydrogenToFlashLiteFallback_CallsGeminiTwiceWithDistinctModels()
    {
        List<string> invokedModels = [];
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (model, _, progress) =>
        {
            invokedModels.Add(model);
            progress?.Report(model);

            if (model == "gemini-4-hydrogen")
            {
                return Task.FromResult(SolverResult.Failure(
                    SolverErrorKind.ServiceUnavailable,
                    "High demand / service temporarily unavailable (503).",
                    model));
            }

            return Task.FromResult(SolverResult.Success("64", "Solved by Flash-Lite", model));
        });
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (_, _, _) =>
            Task.FromResult(SolverResult.Success("0", "Should not be called")));
        StubProviderVisionClient openAi = CreateUnusedOpenAiClient();
        InMemoryAppLogger logger = new();
        FallbackAiVisionClient client = new(gemini, deepSeek, openAi, new FakeSecretProtector(), logger);

        AppSettings settings = new()
        {
            PrimaryProvider = AiProvider.Gemini,
            PrimaryModelName = "gemini-4-hydrogen",
            EnableFallback = true,
            FallbackProvider = AiProvider.Gemini,
            FallbackModelName = "gemini-3.5-flash-lite",
            EncryptedApiKey = "enc:gem-key"
        };

        List<string> reportedModels = [];
        DirectProgress<string> progress = new(reportedModels.Add);

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "gem-key", CancellationToken.None, progress);

        Assert.True(result.IsSuccess);
        Assert.True(result.UsedFallback);
        Assert.Equal("64", result.FinalAnswer);
        Assert.Equal("gemini-3.5-flash-lite (fallback)", result.ModelUsed);
        Assert.Equal(["gemini-4-hydrogen", "gemini-3.5-flash-lite"], invokedModels);
        Assert.Equal(["gemini-4-hydrogen", "gemini-3.5-flash-lite (fallback)"], reportedModels);
        Assert.Equal(2, gemini.CallCount);
        Assert.Equal(0, deepSeek.CallCount);
    }

    [Fact]
    public async Task SolveAsync_PrimaryServiceUnavailable503_ReportsLiveProgressAndPreservesFallbackSuffix()
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (model, _, progress) =>
        {
            progress?.Report(model);
            return Task.FromResult(SolverResult.Failure(
                SolverErrorKind.ServiceUnavailable,
                "High demand / service temporarily unavailable (503).",
                model));
        });
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (model, _, progress) =>
        {
            // Should be null because FallbackAiVisionClient already reported "deepseek-flash (fallback)".
            progress?.Report(model);
            return Task.FromResult(SolverResult.Success("42", "Solved via DeepSeek", model));
        });
        FallbackAiVisionClient client = new(gemini, deepSeek, CreateUnusedOpenAiClient(), new FakeSecretProtector());

        AppSettings settings = new()
        {
            PrimaryProvider = AiProvider.Gemini,
            PrimaryModelName = "gemini-4-hydrogen",
            EnableFallback = true,
            FallbackProvider = AiProvider.DeepSeek,
            FallbackModelName = "deepseek-flash",
            EncryptedDeepSeekApiKey = "enc:ds-key"
        };

        List<string> reportedModels = [];
        DirectProgress<string> progress = new(reportedModels.Add);

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "gemini-key", CancellationToken.None, progress);

        Assert.True(result.IsSuccess);
        Assert.True(result.UsedFallback);
        Assert.Equal(["gemini-4-hydrogen", "deepseek-flash (fallback)"], reportedModels);
        Assert.Equal("deepseek-flash (fallback)", result.ModelUsed);
        Assert.Null(deepSeek.LastProgress);
    }

    [Fact]
    public async Task SolveAsync_BothPrimaryAndFallbackFail_ReturnsCombinedErrorWithBothDetailsAndLogsError()
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (model, _, _) => Task.FromResult(SolverResult.Failure(
            SolverErrorKind.ServiceUnavailable,
            "High demand / service temporarily unavailable (503).",
            model)));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (model, _, _) => Task.FromResult(SolverResult.Failure(
            SolverErrorKind.RateLimited,
            "DeepSeek API rate limit reached.",
            model)));
        StubProviderVisionClient openAi = CreateUnusedOpenAiClient();
        InMemoryAppLogger logger = new();
        FallbackAiVisionClient client = new(gemini, deepSeek, openAi, new FakeSecretProtector(), logger);

        AppSettings settings = new()
        {
            PrimaryProvider = AiProvider.Gemini,
            PrimaryModelName = "gemini-4-hydrogen",
            EnableFallback = true,
            FallbackProvider = AiProvider.DeepSeek,
            FallbackModelName = "deepseek-flash",
            EncryptedDeepSeekApiKey = "enc:ds-key"
        };

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "gemini-key");

        Assert.False(result.IsSuccess);
        Assert.True(result.UsedFallback);
        Assert.Equal(SolverErrorKind.RateLimited, result.ErrorKind);
        Assert.Equal("deepseek-flash (fallback)", result.ModelUsed);
        Assert.Contains("Gemini (gemini-4-hydrogen): High demand / service temporarily unavailable (503).", result.ErrorMessage);
        Assert.Contains("DeepSeek fallback (deepseek-flash): DeepSeek API rate limit reached.", result.ErrorMessage);
        Assert.Contains(logger.GetEntries(), e => e.Level == AppLogLevel.Warning);
        Assert.Contains(logger.GetEntries(), e => e.Level == AppLogLevel.Error);
    }

    [Fact]
    public async Task SolveAsync_PrimaryCancelled_DoesNotTriggerFallback()
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (model, _, _) =>
            Task.FromResult(SolverResult.Failure(SolverErrorKind.Cancelled, "Cancelled", model)));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (_, _, _) =>
            Task.FromResult(SolverResult.Success("7", "Should not run")));
        FallbackAiVisionClient client = new(gemini, deepSeek, CreateUnusedOpenAiClient(), new FakeSecretProtector());

        AppSettings settings = new()
        {
            EnableFallback = true,
            EncryptedDeepSeekApiKey = "enc:ds-key"
        };

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "gemini-key");

        Assert.False(result.IsSuccess);
        Assert.False(result.UsedFallback);
        Assert.Equal(SolverErrorKind.Cancelled, result.ErrorKind);
        Assert.Equal(1, gemini.CallCount);
        Assert.Equal(0, deepSeek.CallCount);
    }

    [Fact]
    public async Task SolveAsync_FallbackDisabled_ReturnsPrimaryFailureWithoutUsedFallback()
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (model, _, _) =>
            Task.FromResult(SolverResult.Failure(SolverErrorKind.RateLimited, "429", model)));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (_, _, _) =>
            Task.FromResult(SolverResult.Success("7", "Should not run")));
        StubProviderVisionClient openAi = CreateUnusedOpenAiClient();
        InMemoryAppLogger logger = new();
        FallbackAiVisionClient client = new(gemini, deepSeek, openAi, new FakeSecretProtector(), logger);

        AppSettings settings = new()
        {
            EnableFallback = false,
            EncryptedDeepSeekApiKey = "enc:ds-key"
        };

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "gemini-key");

        Assert.False(result.IsSuccess);
        Assert.False(result.UsedFallback);
        Assert.Equal(SolverErrorKind.RateLimited, result.ErrorKind);
        Assert.Equal(1, gemini.CallCount);
        Assert.Equal(0, deepSeek.CallCount);
        Assert.Contains(logger.GetEntries(), e => e.Level == AppLogLevel.Error);
    }

    [Fact]
    public async Task SolveAsync_EmptyPrimaryKeyWithEnabledFallback_CallsFallbackDirectlyWithUsedFallbackTrue()
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (model, _, _) =>
            Task.FromResult(SolverResult.Failure(SolverErrorKind.MissingApiKey, "Missing", model)));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (model, _, progress) =>
        {
            progress?.Report(model);
            return Task.FromResult(SolverResult.Success("12", "Direct DeepSeek", model));
        });
        FallbackAiVisionClient client = new(gemini, deepSeek, CreateUnusedOpenAiClient(), new FakeSecretProtector());

        AppSettings settings = new()
        {
            EnableFallback = true,
            FallbackProvider = AiProvider.DeepSeek,
            FallbackModelName = "deepseek-flash",
            EncryptedDeepSeekApiKey = "enc:ds-only-key"
        };

        List<string> reportedModels = [];
        DirectProgress<string> progress = new(reportedModels.Add);

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, string.Empty, CancellationToken.None, progress);

        Assert.True(result.IsSuccess);
        Assert.True(result.UsedFallback);
        Assert.Equal("12", result.FinalAnswer);
        Assert.Equal("deepseek-flash", result.ModelUsed);
        Assert.Equal(["deepseek-flash"], reportedModels);
        Assert.Equal(0, gemini.CallCount);
        Assert.Equal(1, deepSeek.CallCount);
        Assert.Equal("ds-only-key", deepSeek.LastApiKey);
    }

    [Fact]
    public async Task SolveAsync_EmptyPrimaryKeyAndMissingFallbackKey_ReturnsMissingApiKeyWithoutCallingClients()
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (_, _, _) => Task.FromResult(SolverResult.Success("1", "No")));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (_, _, _) => Task.FromResult(SolverResult.Success("2", "No")));
        StubProviderVisionClient openAi = CreateUnusedOpenAiClient();
        InMemoryAppLogger logger = new();
        FallbackAiVisionClient client = new(gemini, deepSeek, openAi, new FakeSecretProtector(), logger);

        AppSettings settings = new()
        {
            EnableFallback = true,
            EncryptedDeepSeekApiKey = string.Empty
        };

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "   ");

        Assert.False(result.IsSuccess);
        Assert.False(result.UsedFallback);
        Assert.Equal(SolverErrorKind.MissingApiKey, result.ErrorKind);
        Assert.Equal(0, gemini.CallCount);
        Assert.Equal(0, deepSeek.CallCount);
        Assert.Contains(logger.GetEntries(), e => e.Level == AppLogLevel.Error && e.Message.Contains("missing"));
    }

    [Fact]
    public async Task SolveAsync_GeminiPerAttemptTimeout_GivesDeepSeekFreshUncancelledCallAndSucceeds()
    {
        int geminiCallCount = 0;
        int deepSeekCallCount = 0;
        bool deepSeekSawCancelledToken = true;

        StubHttpMessageHandler geminiHandler = new(async (_, token) =>
        {
            geminiCallCount++;
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        StubHttpMessageHandler deepSeekHandler = new((_, token) =>
        {
            deepSeekCallCount++;
            deepSeekSawCancelledToken = token.IsCancellationRequested;
            const string deepSeekSuccess = """
            {
              "choices": [
                {
                  "finish_reason": "stop",
                  "message": {
                    "role": "assistant",
                    "content": "{\"finalAnswer\":\"42\",\"explanation\":\"DeepSeek solved after Gemini timed out.\"}"
                  }
                }
              ]
            }
            """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(deepSeekSuccess, Encoding.UTF8, "application/json")
            });
        });

        using HttpClient geminiHttp = new(geminiHandler) { Timeout = Timeout.InfiniteTimeSpan };
        using HttpClient deepSeekHttp = new(deepSeekHandler) { Timeout = Timeout.InfiniteTimeSpan };
        using GeminiVisionClient geminiClient = new(geminiHttp, TimeSpan.FromMilliseconds(50));
        using DeepSeekVisionClient deepSeekClient = new(deepSeekHttp, TimeSpan.FromSeconds(5));
        FallbackAiVisionClient client = new(geminiClient, deepSeekClient, CreateUnusedOpenAiClient(), new FakeSecretProtector());

        AppSettings settings = new()
        {
            PrimaryProvider = AiProvider.Gemini,
            PrimaryModelName = "gemini-4-hydrogen",
            EnableFallback = true,
            FallbackProvider = AiProvider.DeepSeek,
            FallbackModelName = "deepseek-flash",
            EncryptedDeepSeekApiKey = "enc:ds-key"
        };

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "gemini-key");

        Assert.True(result.IsSuccess);
        Assert.True(result.UsedFallback);
        Assert.Equal("42", result.FinalAnswer);
        Assert.Equal("DeepSeek solved after Gemini timed out.", result.Explanation);
        Assert.Equal("deepseek-flash (fallback)", result.ModelUsed);
        Assert.Equal(1, geminiCallCount);
        Assert.Equal(1, deepSeekCallCount);
        Assert.False(deepSeekSawCancelledToken);
    }

    private static StubProviderVisionClient CreateUnusedOpenAiClient() =>
        new(AiProvider.OpenAiCompatible, (_, _, _) =>
            Task.FromResult(SolverResult.Success("0", "Unused")));

    [Fact]
    public async Task SolveAsync_OpenAiCompatibleLocalEndpointWithoutApiKey_CallsPrimaryDirectly()
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (_, _, _) =>
            Task.FromResult(SolverResult.Success("1", "Unused")));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (_, _, _) =>
            Task.FromResult(SolverResult.Success("2", "Unused")));
        StubProviderVisionClient openAi = new(AiProvider.OpenAiCompatible, (model, _, _) =>
            Task.FromResult(SolverResult.Success("local-ok", "Ollama response", model)));
        FallbackAiVisionClient client = new(gemini, deepSeek, openAi, new FakeSecretProtector());

        AppSettings settings = new()
        {
            PrimaryProvider = AiProvider.OpenAiCompatible,
            PrimaryModelName = "gemma3:12b",
            OpenAiCompatibleBaseUrl = "http://localhost:11434/v1",
            EnableFallback = false
        };

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, string.Empty);

        Assert.True(result.IsSuccess);
        Assert.False(result.UsedFallback);
        Assert.Equal("local-ok", result.FinalAnswer);
        Assert.Equal(1, openAi.CallCount);
        Assert.Equal("gemma3:12b", openAi.LastModelName);
        Assert.Equal(string.Empty, openAi.LastApiKey);
    }

    [Fact]
    public async Task SolveAsync_GeminiFails_FallsBackToLocalOpenAiCompatibleWithoutApiKey()
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (model, _, _) =>
            Task.FromResult(SolverResult.Failure(SolverErrorKind.ServiceUnavailable, "503", model)));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (_, _, _) =>
            Task.FromResult(SolverResult.Success("2", "Unused")));
        StubProviderVisionClient openAi = new(AiProvider.OpenAiCompatible, (model, _, _) =>
            Task.FromResult(SolverResult.Success("local-fallback", "Solved locally", model)));
        FallbackAiVisionClient client = new(gemini, deepSeek, openAi, new FakeSecretProtector());

        AppSettings settings = new()
        {
            PrimaryProvider = AiProvider.Gemini,
            PrimaryModelName = "gemini-4-hydrogen",
            EnableFallback = true,
            FallbackProvider = AiProvider.OpenAiCompatible,
            FallbackModelName = "qwen2.5vl:7b",
            OpenAiCompatibleBaseUrl = "http://127.0.0.1:11434/v1"
        };

        SolverResult result = await client.SolveAsync(SamplePngBytes, settings, "gemini-key");

        Assert.True(result.IsSuccess);
        Assert.True(result.UsedFallback);
        Assert.Equal("local-fallback", result.FinalAnswer);
        Assert.Equal("qwen2.5vl:7b (fallback)", result.ModelUsed);
        Assert.Equal(1, openAi.CallCount);
    }

    [Theory]
    [InlineData(AiProvider.Gemini)]
    [InlineData(AiProvider.DeepSeek)]
    [InlineData(AiProvider.OpenAiCompatible)]
    public async Task TestConnectionAsync_DelegatesToMatchingProviderClient(AiProvider targetProvider)
    {
        StubProviderVisionClient gemini = new(AiProvider.Gemini, (_, _, _) => Task.FromResult(SolverResult.Success("1", "")));
        StubProviderVisionClient deepSeek = new(AiProvider.DeepSeek, (_, _, _) => Task.FromResult(SolverResult.Success("2", "")));
        StubProviderVisionClient openAi = new(AiProvider.OpenAiCompatible, (_, _, _) => Task.FromResult(SolverResult.Success("3", "")));
        FallbackAiVisionClient client = new(gemini, deepSeek, openAi, new FakeSecretProtector());

        ConnectionTestResult result = await client.TestConnectionAsync(
            targetProvider,
            "test-model",
            new AppSettings(),
            "test-key");

        Assert.True(result.IsSuccess);
        Assert.Equal("test-model", result.ModelName);
        Assert.Equal(targetProvider == AiProvider.Gemini ? 1 : 0, gemini.TestConnectionCallCount);
        Assert.Equal(targetProvider == AiProvider.DeepSeek ? 1 : 0, deepSeek.TestConnectionCallCount);
        Assert.Equal(targetProvider == AiProvider.OpenAiCompatible ? 1 : 0, openAi.TestConnectionCallCount);
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class StubProviderVisionClient(
        AiProvider provider,
        Func<string, string, IProgress<string>?, Task<SolverResult>> handler) : IProviderVisionClient
    {
        public AiProvider Provider { get; } = provider;
        public int CallCount { get; private set; }
        public int TestConnectionCallCount { get; private set; }
        public string? LastModelName { get; private set; }
        public string? LastApiKey { get; private set; }
        public IProgress<string>? LastProgress { get; private set; }

        public Task<SolverResult> SolveAsync(
            byte[] pngImageBytes,
            string modelName,
            AppSettings settings,
            string apiKey,
            CancellationToken cancellationToken = default,
            IProgress<string>? activeModelProgress = null)
        {
            CallCount++;
            LastModelName = modelName;
            LastApiKey = apiKey;
            LastProgress = activeModelProgress;
            return handler(modelName, apiKey, activeModelProgress);
        }

        public Task<ConnectionTestResult> TestConnectionAsync(
            string modelName,
            AppSettings settings,
            string apiKey,
            CancellationToken cancellationToken = default)
        {
            TestConnectionCallCount++;
            LastModelName = modelName;
            LastApiKey = apiKey;
            return Task.FromResult(ConnectionTestResult.Success(modelName, 12, "OK"));
        }
    }

    private sealed class DirectProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    private sealed class FakeSecretProtector : ISecretProtector
    {
        public string Protect(string plainText) =>
            string.IsNullOrEmpty(plainText) ? string.Empty : $"enc:{plainText}";

        public string Unprotect(string protectedData) =>
            protectedData.StartsWith("enc:", StringComparison.Ordinal)
                ? protectedData[4..]
                : string.Empty;
    }
}
