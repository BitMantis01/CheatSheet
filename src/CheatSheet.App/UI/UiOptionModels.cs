using CheatSheet.Core.Models;
using CheatSheet.Core.Services;

namespace CheatSheet.App.UI;

internal sealed record PromptModeOption(PromptMode Mode, string DisplayName)
{
    public static IReadOnlyList<PromptModeOption> All { get; } = Enum.GetValues<PromptMode>()
        .Select(mode => new PromptModeOption(mode, PromptInstructionBuilder.GetDisplayLabels(mode).ModeName))
        .ToArray();

    public static PromptModeOption FindOrDefault(PromptMode mode) =>
        All.FirstOrDefault(option => option.Mode == mode) ?? All[0];

    public override string ToString() => DisplayName;
}

internal sealed record ProviderOption(AiProvider Provider, string DisplayName)
{
    public static IReadOnlyList<ProviderOption> PrimaryChoices { get; } =
    [
        new(AiProvider.Gemini, "Gemini"),
        new(AiProvider.DeepSeek, "DeepSeek"),
        new(AiProvider.OpenAiCompatible, "OpenAI-Compatible")
    ];

    public static IReadOnlyList<ProviderOption> FallbackChoices { get; } =
    [
        new(AiProvider.DeepSeek, "DeepSeek"),
        new(AiProvider.Gemini, "Gemini"),
        new(AiProvider.OpenAiCompatible, "OpenAI-Compatible")
    ];

    public static ProviderOption FindOrDefault(IReadOnlyList<ProviderOption> choices, AiProvider provider) =>
        choices.FirstOrDefault(option => option.Provider == provider) ?? choices[0];

    public override string ToString() => DisplayName;
}
