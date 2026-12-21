using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;

namespace CheatSheet.App.Storage;

public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsFilePath;

    public JsonSettingsStore()
        : this(GetDefaultSettingsFilePath())
    {
    }

    public JsonSettingsStore(string settingsFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsFilePath);
        _settingsFilePath = settingsFilePath;
    }

    public AppSettings Load()
    {
        if (!File.Exists(_settingsFilePath))
        {
            return new AppSettings();
        }

        try
        {
            string json = File.ReadAllText(_settingsFilePath);
            using JsonDocument document = JsonDocument.Parse(json);
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
            if (loaded is null)
            {
                return new AppSettings();
            }

            AppSettings migrated = ApplyLegacyMigration(loaded, document.RootElement);
            return Normalize(migrated);
        }
        catch (IOException)
        {
            return new AppSettings();
        }
        catch (UnauthorizedAccessException)
        {
            return new AppSettings();
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        AppSettings normalized = Normalize(settings);
        EnsureParentDirectoryExists();

        string tempFilePath = $"{_settingsFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            string json = JsonSerializer.Serialize(normalized, SerializerOptions);
            File.WriteAllText(tempFilePath, json);
            File.Move(tempFilePath, _settingsFilePath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempFilePath);
            throw;
        }
    }

    private void EnsureParentDirectoryExists()
    {
        string? directory = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static AppSettings ApplyLegacyMigration(AppSettings loaded, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return loaded;
        }

        string primaryModelName = loaded.PrimaryModelName;
        if (!HasJsonProperty(root, "primaryModelName") &&
            TryGetStringProperty(root, "modelName", out string legacyModelName))
        {
            primaryModelName = legacyModelName;
        }

        string fallbackModelName = loaded.FallbackModelName;
        if (!HasJsonProperty(root, "fallbackModelName") &&
            TryGetStringProperty(root, "deepSeekModelName", out string legacyDeepSeekModelName))
        {
            fallbackModelName = legacyDeepSeekModelName;
        }

        bool enableFallback = loaded.EnableFallback;
        if (!HasJsonProperty(root, "enableFallback") &&
            TryGetBooleanProperty(root, "enableDeepSeekFallback", out bool legacyEnableFallback))
        {
            enableFallback = legacyEnableFallback;
        }

        return loaded with
        {
            PrimaryModelName = primaryModelName,
            FallbackModelName = fallbackModelName,
            EnableFallback = enableFallback
        };
    }

    private static bool HasJsonProperty(JsonElement root, string propertyName) =>
        TryFindProperty(root, propertyName, out _);

    private static bool TryGetStringProperty(JsonElement root, string propertyName, out string value)
    {
        if (TryFindProperty(root, propertyName, out JsonElement element) &&
            element.ValueKind == JsonValueKind.String)
        {
            string? candidate = element.GetString();
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                value = candidate.Trim();
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetBooleanProperty(JsonElement root, string propertyName, out bool value)
    {
        if (TryFindProperty(root, propertyName, out JsonElement element) &&
            (element.ValueKind == JsonValueKind.True || element.ValueKind == JsonValueKind.False))
        {
            value = element.GetBoolean();
            return true;
        }

        value = false;
        return false;
    }

    private static bool TryFindProperty(JsonElement root, string propertyName, out JsonElement value)
    {
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static AppSettings Normalize(AppSettings settings)
    {
        var defaults = new AppSettings();

        double opacity = double.IsFinite(settings.Opacity)
            ? Math.Clamp(settings.Opacity, AppSettings.MinOpacity, AppSettings.MaxOpacity)
            : defaults.Opacity;

        int maxWidth = Math.Clamp(settings.MaxWidth, AppSettings.MinOverlayWidth, AppSettings.MaxOverlayWidth);

        double fontSize = double.IsFinite(settings.FontSize)
            ? Math.Clamp(settings.FontSize, AppSettings.MinFontSize, AppSettings.MaxFontSize)
            : defaults.FontSize;

        AiProvider primaryProvider = Enum.IsDefined(settings.PrimaryProvider)
            ? settings.PrimaryProvider
            : defaults.PrimaryProvider;

        string primaryModelName = string.IsNullOrWhiteSpace(settings.PrimaryModelName)
            ? AppSettings.GetDefaultModel(primaryProvider)
            : settings.PrimaryModelName.Trim();

        AiProvider fallbackProvider = Enum.IsDefined(settings.FallbackProvider)
            ? settings.FallbackProvider
            : defaults.FallbackProvider;

        string fallbackModelName = string.IsNullOrWhiteSpace(settings.FallbackModelName)
            ? AppSettings.GetDefaultModel(fallbackProvider)
            : settings.FallbackModelName.Trim();

        ThinkingLevel thinkingLevel = Enum.IsDefined(settings.ThinkingLevel)
            ? settings.ThinkingLevel
            : defaults.ThinkingLevel;

        PromptMode promptMode = Enum.IsDefined(settings.PromptMode)
            ? settings.PromptMode
            : PromptMode.StudySolver;

        string translateTargetLanguage = string.IsNullOrWhiteSpace(settings.TranslateTargetLanguage)
            ? AppSettings.DefaultTranslateTargetLanguage
            : settings.TranslateTargetLanguage.Trim();

        string openAiCompatibleBaseUrl = string.IsNullOrWhiteSpace(settings.OpenAiCompatibleBaseUrl)
            ? AppSettings.DefaultOpenAiCompatibleBaseUrl
            : settings.OpenAiCompatibleBaseUrl.Trim();

        OverlayTheme theme = Enum.IsDefined(settings.Theme)
            ? settings.Theme
            : defaults.Theme;

        SelectionOutlineStyle selectionOutlineStyle = Enum.IsDefined(settings.SelectionOutlineStyle)
            ? settings.SelectionOutlineStyle
            : defaults.SelectionOutlineStyle;

        string selectionOutlineColor = NormalizeHexColor(settings.SelectionOutlineColor);

        double selectionOutlineThickness = double.IsFinite(settings.SelectionOutlineThickness)
            ? Math.Clamp(settings.SelectionOutlineThickness, AppSettings.MinSelectionThickness, AppSettings.MaxSelectionThickness)
            : defaults.SelectionOutlineThickness;

        double selectionOutlineOpacity = double.IsFinite(settings.SelectionOutlineOpacity)
            ? Math.Clamp(settings.SelectionOutlineOpacity, AppSettings.MinSelectionOpacity, AppSettings.MaxSelectionOpacity)
            : defaults.SelectionOutlineOpacity;

        HotkeyBinding captureHotkey = settings.CaptureHotkey is { IsValid: true }
            ? settings.CaptureHotkey
            : HotkeyBinding.DefaultCapture;

        HotkeyBinding dismissHotkey = settings.DismissHotkey is { IsValid: true }
            ? settings.DismissHotkey
            : HotkeyBinding.DefaultDismiss;

        string updateRepository = string.IsNullOrWhiteSpace(settings.UpdateRepository)
            ? AppSettings.DefaultUpdateRepository
            : settings.UpdateRepository.Trim();

        return settings with
        {
            PrimaryProvider = primaryProvider,
            PrimaryModelName = primaryModelName,
            FallbackProvider = fallbackProvider,
            FallbackModelName = fallbackModelName,
            PromptMode = promptMode,
            TranslateTargetLanguage = translateTargetLanguage,
            CustomPrompt = settings.CustomPrompt ?? string.Empty,
            ThinkingLevel = thinkingLevel,
            Opacity = opacity,
            MaxWidth = maxWidth,
            FontSize = fontSize,
            Theme = theme,
            CaptureHotkey = captureHotkey,
            DismissHotkey = dismissHotkey,
            EncryptedApiKey = settings.EncryptedApiKey ?? string.Empty,
            EncryptedDeepSeekApiKey = settings.EncryptedDeepSeekApiKey ?? string.Empty,
            OpenAiCompatibleBaseUrl = openAiCompatibleBaseUrl,
            EncryptedOpenAiCompatibleApiKey = settings.EncryptedOpenAiCompatibleApiKey ?? string.Empty,
            SelectionOutlineStyle = selectionOutlineStyle,
            SelectionOutlineColor = selectionOutlineColor,
            SelectionOutlineThickness = selectionOutlineThickness,
            SelectionOutlineOpacity = selectionOutlineOpacity,
            UpdateRepository = updateRepository,
            EncryptedGitHubToken = settings.EncryptedGitHubToken ?? string.Empty
        };
    }

    private static string NormalizeHexColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return AppSettings.DefaultSelectionOutlineColor;
        }

        string trimmed = color.Trim();
        if (!trimmed.StartsWith('#'))
        {
            return AppSettings.DefaultSelectionOutlineColor;
        }

        ReadOnlySpan<char> hexDigits = trimmed.AsSpan(1);
        if (hexDigits.Length is not (3 or 6 or 8))
        {
            return AppSettings.DefaultSelectionOutlineColor;
        }

        foreach (char ch in hexDigits)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return AppSettings.DefaultSelectionOutlineColor;
            }
        }

        return trimmed;
    }

    private static string GetDefaultSettingsFilePath()
    {
        string appDataDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appDataDirectory, "CheatSheet", "settings.json");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
