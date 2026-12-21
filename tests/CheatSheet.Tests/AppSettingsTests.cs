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
        Assert.Equal("gemini-4-hydrogen", AppSettings.GetDefaultModel(AiProvider.Gemini));
        Assert.Equal("deepseek-flash", AppSettings.GetDefaultModel(AiProvider.DeepSeek));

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
            EncryptedDeepSeekApiKey = "enc:deepseek"
        };

        Assert.Equal("deepseek-flash", blankModels.ResolvePrimaryModelName());
        Assert.Equal("gemini-4-hydrogen", blankModels.ResolveFallbackModelName());
        Assert.Equal("enc:gemini", blankModels.GetEncryptedApiKey(AiProvider.Gemini));
        Assert.Equal("enc:deepseek", blankModels.GetEncryptedApiKey(AiProvider.DeepSeek));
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
            EncryptedGitHubToken = "enc:gh-token"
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
    }
}
