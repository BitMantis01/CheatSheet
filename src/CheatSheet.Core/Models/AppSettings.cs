namespace CheatSheet.Core.Models;

public sealed record AppSettings
{
    public const string DefaultModelName = "gemini-4-hydrogen";
    public const string DefaultDeepSeekModelName = "deepseek-flash";
    public const string DefaultOpenAiCompatibleBaseUrl = "https://api.openai.com/v1";
    public const string DefaultOpenAiCompatibleModelName = "gpt-4.1-mini";
    public const string DefaultTranslateTargetLanguage = "English";
    public const double MinOpacity = 0.15;
    public const double MaxOpacity = 1.00;
    public const int MinOverlayWidth = 220;
    public const int MaxOverlayWidth = 640;
    public const double MinFontSize = 10.0;
    public const double MaxFontSize = 24.0;
    public const string DefaultSelectionOutlineColor = "#000000";
    public const double MinSelectionThickness = 0.5;
    public const double MaxSelectionThickness = 5.0;
    public const double MinSelectionOpacity = 0.15;
    public const double MaxSelectionOpacity = 1.0;
    public const string DefaultUpdateRepository = "BitMantis01/CheatSheet";

    public static IReadOnlyList<string> PresetModels { get; } =
    [
        DefaultModelName,
        "gemini-3.5-flash-lite",
        "gemma-4-31b-it"
    ];

    public static IReadOnlyList<string> PresetDeepSeekModels { get; } =
    [
        DefaultDeepSeekModelName
    ];

    public static IReadOnlyList<string> PresetOpenAiCompatibleModels { get; } =
    [
        DefaultOpenAiCompatibleModelName,
        "meta-llama/llama-4-scout-17b-16e-instruct",
        "gemma3:12b",
        "qwen2.5vl:7b"
    ];

    public static IReadOnlyDictionary<string, string> PresetOpenAiCompatibleEndpoints { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["OpenAI"] = DefaultOpenAiCompatibleBaseUrl,
            ["Groq"] = "https://api.groq.com/openai/v1",
            ["OpenRouter"] = "https://openrouter.ai/api/v1",
            ["Ollama"] = "http://localhost:11434/v1"
        };

    public AiProvider PrimaryProvider { get; init; } = AiProvider.Gemini;
    public string PrimaryModelName { get; init; } = DefaultModelName;
    public bool EnableFallback { get; init; }
    public AiProvider FallbackProvider { get; init; } = AiProvider.DeepSeek;
    public string FallbackModelName { get; init; } = DefaultDeepSeekModelName;
    public PromptMode PromptMode { get; init; } = PromptMode.StudySolver;
    public string TranslateTargetLanguage { get; init; } = DefaultTranslateTargetLanguage;
    public string CustomPrompt { get; init; } = string.Empty;
    public ThinkingLevel ThinkingLevel { get; init; } = ThinkingLevel.Low;
    public double Opacity { get; init; } = 0.88;
    public int MaxWidth { get; init; } = 360;
    public double FontSize { get; init; } = 13.0;
    public int CursorOffsetX { get; init; } = 18;
    public int CursorOffsetY { get; init; } = 18;
    public bool ShowExplanation { get; init; } = true;
    public OverlayTheme Theme { get; init; } = OverlayTheme.Dark;
    public bool TransparentBackground { get; init; }
    public HotkeyBinding CaptureHotkey { get; init; } = HotkeyBinding.DefaultCapture;
    public HotkeyBinding DismissHotkey { get; init; } = HotkeyBinding.DefaultDismiss;
    public string EncryptedApiKey { get; init; } = string.Empty;
    public string EncryptedDeepSeekApiKey { get; init; } = string.Empty;
    public string OpenAiCompatibleBaseUrl { get; init; } = DefaultOpenAiCompatibleBaseUrl;
    public string EncryptedOpenAiCompatibleApiKey { get; init; } = string.Empty;
    public SelectionOutlineStyle SelectionOutlineStyle { get; init; } = SelectionOutlineStyle.Dashed;
    public string SelectionOutlineColor { get; init; } = DefaultSelectionOutlineColor;
    public double SelectionOutlineThickness { get; init; } = 1.0;
    public double SelectionOutlineOpacity { get; init; } = 0.75;
    public bool SelectionFillEnabled { get; init; }
    public string UpdateRepository { get; init; } = DefaultUpdateRepository;
    public string EncryptedGitHubToken { get; init; } = string.Empty;

    public static IReadOnlyList<string> GetPresetModels(AiProvider provider) =>
        provider switch
        {
            AiProvider.Gemini => PresetModels,
            AiProvider.DeepSeek => PresetDeepSeekModels,
            AiProvider.OpenAiCompatible => PresetOpenAiCompatibleModels,
            _ => PresetModels
        };

    public static string GetDefaultModel(AiProvider provider) =>
        provider switch
        {
            AiProvider.Gemini => DefaultModelName,
            AiProvider.DeepSeek => DefaultDeepSeekModelName,
            AiProvider.OpenAiCompatible => DefaultOpenAiCompatibleModelName,
            _ => DefaultModelName
        };

    public static bool IsLocalEndpoint(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return false;
        }

        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        string host = uri.Host.Trim('[', ']');
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(host, "127.0.0.1", StringComparison.Ordinal) ||
               string.Equals(host, "::1", StringComparison.Ordinal);
    }

    public string ResolvePrimaryModelName() =>
        string.IsNullOrWhiteSpace(PrimaryModelName)
            ? GetDefaultModel(PrimaryProvider)
            : PrimaryModelName.Trim();

    public string ResolveFallbackModelName() =>
        string.IsNullOrWhiteSpace(FallbackModelName)
            ? GetDefaultModel(FallbackProvider)
            : FallbackModelName.Trim();

    public string GetEncryptedApiKey(AiProvider provider) =>
        provider switch
        {
            AiProvider.Gemini => EncryptedApiKey,
            AiProvider.DeepSeek => EncryptedDeepSeekApiKey,
            AiProvider.OpenAiCompatible => EncryptedOpenAiCompatibleApiKey,
            _ => string.Empty
        };
}
