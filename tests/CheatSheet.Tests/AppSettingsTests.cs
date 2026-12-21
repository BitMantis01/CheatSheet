using System.Text.Json;
using System.Text.Json.Serialization;
using CheatSheet.Core.Models;
using Xunit;

namespace CheatSheet.Tests;

public sealed class AppSettingsTests
{
    private static readonly JsonSerializerOptions StoreSerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void Defaults_IncludePrimaryFallbackModelsAndMinimalSelectionBox()
    {
        var settings = new AppSettings();

        Assert.Equal(AiProvider.Gemini, settings.PrimaryProvider);
        Assert.Equal(AppSettings.DefaultModelName, settings.PrimaryModelName);
        Assert.Equal("gemini-4-hydrogen", settings.PrimaryModelName);
        Assert.False(settings.EnableFallback);
        Assert.Equal(AiProvider.DeepSeek, settings.FallbackProvider);
        Assert.Equal(AppSettings.DefaultDeepSeekModelName, settings.FallbackModelName);
        Assert.Equal("deepseek-flash", settings.FallbackModelName);
        Assert.Equal(string.Empty, settings.EncryptedApiKey);
        Assert.Equal(string.Empty, settings.EncryptedDeepSeekApiKey);

        Assert.Equal(AppSettings.PresetModels, AppSettings.GetPresetModels(AiProvider.Gemini));
        Assert.Equal(["deepseek-flash"], AppSettings.GetPresetModels(AiProvider.DeepSeek));
        Assert.Equal(AppSettings.PresetOpenAiCompatibleModels, AppSettings.GetPresetModels(AiProvider.OpenAiCompatible));
        Assert.Equal("gemini-4-hydrogen", AppSettings.GetDefaultModel(AiProvider.Gemini));
        Assert.Equal("deepseek-flash", AppSettings.GetDefaultModel(AiProvider.DeepSeek));
        Assert.Equal("gpt-4.1-mini", AppSettings.GetDefaultModel(AiProvider.OpenAiCompatible));
        Assert.Equal(PromptMode.StudySolver, settings.PromptMode);
        Assert.Equal("English", settings.TranslateTargetLanguage);
        Assert.Equal(string.Empty, settings.CustomPrompt);
        Assert.Equal("https://api.openai.com/v1", settings.OpenAiCompatibleBaseUrl);
        Assert.Equal(string.Empty, settings.EncryptedOpenAiCompatibleApiKey);
        Assert.Equal("https://api.groq.com/openai/v1", AppSettings.PresetOpenAiCompatibleEndpoints["Groq"]);
        Assert.Equal("https://openrouter.ai/api/v1", AppSettings.PresetOpenAiCompatibleEndpoints["OpenRouter"]);
        Assert.Equal("http://localhost:11434/v1", AppSettings.PresetOpenAiCompatibleEndpoints["Ollama"]);

        Assert.False(settings.TransparentBackground);
        Assert.Equal(SelectionOutlineStyle.Dashed, settings.SelectionOutlineStyle);
        Assert.Equal(AppSettings.DefaultSelectionOutlineColor, settings.SelectionOutlineColor);
        Assert.Equal("#000000", settings.SelectionOutlineColor);
        Assert.Equal(1.0, settings.SelectionOutlineThickness);
        Assert.Equal(0.75, settings.SelectionOutlineOpacity);
        Assert.False(settings.SelectionFillEnabled);
        Assert.Equal(AppSettings.DefaultUpdateRepository, settings.UpdateRepository);
        Assert.Equal("BitMantis01/CheatSheet", settings.UpdateRepository);
        Assert.Equal(string.Empty, settings.EncryptedGitHubToken);
    }

    [Fact]
    public void ResolveHelpers_ReturnTrimmedModelOrProviderDefaultAndMatchingEncryptedKey()
    {
        AppSettings blankModels = new()
        {
            PrimaryProvider = AiProvider.DeepSeek,
            PrimaryModelName = "   ",
            FallbackProvider = AiProvider.Gemini,
            FallbackModelName = "",
            EncryptedApiKey = "enc:gemini",
            EncryptedDeepSeekApiKey = "enc:deepseek",
            EncryptedOpenAiCompatibleApiKey = "enc:openai"
        };

        Assert.Equal("deepseek-flash", blankModels.ResolvePrimaryModelName());
        Assert.Equal("gemini-4-hydrogen", blankModels.ResolveFallbackModelName());
        Assert.Equal("enc:gemini", blankModels.GetEncryptedApiKey(AiProvider.Gemini));
        Assert.Equal("enc:deepseek", blankModels.GetEncryptedApiKey(AiProvider.DeepSeek));
        Assert.Equal("enc:openai", blankModels.GetEncryptedApiKey(AiProvider.OpenAiCompatible));
    }

    [Theory]
    [InlineData("http://localhost:11434/v1", true)]
    [InlineData("https://LOCALHOST/v1", true)]
    [InlineData("http://127.0.0.1:1234/v1", true)]
    [InlineData("http://[::1]:11434/v1", true)]
    [InlineData("https://api.openai.com/v1", false)]
    [InlineData("https://api.groq.com/openai/v1", false)]
    [InlineData("not-a-url", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsLocalEndpoint_DetectsLoopbackHostsOnly(string? baseUrl, bool expected)
    {
        Assert.Equal(expected, AppSettings.IsLocalEndpoint(baseUrl));
    }

    [Fact]
    public void WithExpression_PreservesTransparentBackground()
    {
        var original = new AppSettings { TransparentBackground = true };

        AppSettings updated = original with
        {
            Theme = OverlayTheme.Light,
            FontSize = 16.0
        };

        Assert.True(updated.TransparentBackground);
        Assert.Equal(OverlayTheme.Light, updated.Theme);
    }

    [Fact]
    public void JsonRoundTrip_PreservesProviderRoutingAndSelectionOutlineSettings()
    {
        var original = new AppSettings
        {
            PrimaryProvider = AiProvider.DeepSeek,
            PrimaryModelName = "deepseek-flash",
            EnableFallback = true,
            FallbackProvider = AiProvider.Gemini,
            FallbackModelName = "gemini-3.5-flash-lite",
            Theme = OverlayTheme.Light,
            TransparentBackground = true,
            EncryptedApiKey = "enc:gem-key",
            EncryptedDeepSeekApiKey = "enc:ds-key",
            SelectionOutlineStyle = SelectionOutlineStyle.Dotted,
            SelectionOutlineColor = "#FF3366",
            SelectionOutlineThickness = 2.5,
            SelectionOutlineOpacity = 0.55,
            SelectionFillEnabled = true,
            UpdateRepository = "octocat/CheatSheet",
            EncryptedGitHubToken = "enc:gh-token",
            PromptMode = PromptMode.CodeExplainer,
            TranslateTargetLanguage = "Korean",
            CustomPrompt = "Focus on performance.",
            OpenAiCompatibleBaseUrl = "http://localhost:11434/v1",
            EncryptedOpenAiCompatibleApiKey = "enc:local-key"
        };

        string json = JsonSerializer.Serialize(original, StoreSerializerOptions);
        AppSettings? deserialized = JsonSerializer.Deserialize<AppSettings>(json, StoreSerializerOptions);

        Assert.NotNull(deserialized);
        Assert.Equal(AiProvider.DeepSeek, deserialized.PrimaryProvider);
        Assert.Equal("deepseek-flash", deserialized.PrimaryModelName);
        Assert.True(deserialized.EnableFallback);
        Assert.Equal(AiProvider.Gemini, deserialized.FallbackProvider);
        Assert.Equal("gemini-3.5-flash-lite", deserialized.FallbackModelName);
        Assert.True(deserialized.TransparentBackground);
        Assert.Equal(OverlayTheme.Light, deserialized.Theme);
        Assert.Equal("enc:gem-key", deserialized.EncryptedApiKey);
        Assert.Equal("enc:ds-key", deserialized.EncryptedDeepSeekApiKey);
        Assert.Equal(SelectionOutlineStyle.Dotted, deserialized.SelectionOutlineStyle);
        Assert.Equal("#FF3366", deserialized.SelectionOutlineColor);
        Assert.Equal(2.5, deserialized.SelectionOutlineThickness);
        Assert.Equal(0.55, deserialized.SelectionOutlineOpacity);
        Assert.True(deserialized.SelectionFillEnabled);
        Assert.Equal("octocat/CheatSheet", deserialized.UpdateRepository);
        Assert.Equal("enc:gh-token", deserialized.EncryptedGitHubToken);
        Assert.Equal(PromptMode.CodeExplainer, deserialized.PromptMode);
        Assert.Equal("Korean", deserialized.TranslateTargetLanguage);
        Assert.Equal("Focus on performance.", deserialized.CustomPrompt);
        Assert.Equal("http://localhost:11434/v1", deserialized.OpenAiCompatibleBaseUrl);
        Assert.Equal("enc:local-key", deserialized.EncryptedOpenAiCompatibleApiKey);
    }

    [Fact]
    public void JsonDeserialize_LegacyPayloadWithoutNewFields_PreservesAllDefaults()
    {
        const string legacyJson = """
        {
          "theme": "Dark",
          "showExplanation": true
        }
        """;

        AppSettings? deserialized = JsonSerializer.Deserialize<AppSettings>(legacyJson, StoreSerializerOptions);

        Assert.NotNull(deserialized);
        Assert.Equal(AiProvider.Gemini, deserialized.PrimaryProvider);
        Assert.Equal("gemini-4-hydrogen", deserialized.PrimaryModelName);
        Assert.False(deserialized.EnableFallback);
        Assert.Equal(AiProvider.DeepSeek, deserialized.FallbackProvider);
        Assert.Equal("deepseek-flash", deserialized.FallbackModelName);
        Assert.False(deserialized.TransparentBackground);
        Assert.Equal(string.Empty, deserialized.EncryptedDeepSeekApiKey);
        Assert.Equal(SelectionOutlineStyle.Dashed, deserialized.SelectionOutlineStyle);
        Assert.Equal("#000000", deserialized.SelectionOutlineColor);
        Assert.Equal(1.0, deserialized.SelectionOutlineThickness);
        Assert.Equal(0.75, deserialized.SelectionOutlineOpacity);
        Assert.False(deserialized.SelectionFillEnabled);
        Assert.Equal(AppSettings.DefaultUpdateRepository, deserialized.UpdateRepository);
        Assert.Equal(string.Empty, deserialized.EncryptedGitHubToken);
        Assert.Equal(PromptMode.StudySolver, deserialized.PromptMode);
        Assert.Equal("English", deserialized.TranslateTargetLanguage);
        Assert.Equal(string.Empty, deserialized.CustomPrompt);
        Assert.Equal(AppSettings.DefaultOpenAiCompatibleBaseUrl, deserialized.OpenAiCompatibleBaseUrl);
        Assert.Equal(string.Empty, deserialized.EncryptedOpenAiCompatibleApiKey);
    }

    [Fact]
    public void PromptHistoryEntry_LegacyJsonWithoutMode_DefaultsToStudySolver()
    {
        const string legacyJson = """
        {
          "id": "11111111-1111-1111-1111-111111111111",
          "timestamp": "2026-01-01T00:00:00+00:00",
          "primaryModel": "gemini-4-hydrogen",
          "modelUsed": "gemini-4-hydrogen",
          "usedFallback": false,
          "durationMs": 250,
          "isSuccess": true,
          "finalAnswer": "42",
          "explanation": "6 × 7 = 42",
          "errorKind": "None",
          "errorMessage": "",
          "regionWidth": 100,
          "regionHeight": 80
        }
        """;

        PromptHistoryEntry? entry = JsonSerializer.Deserialize<PromptHistoryEntry>(legacyJson, StoreSerializerOptions);

        Assert.NotNull(entry);
        Assert.Equal(PromptMode.StudySolver, entry.Mode);
    }
}
