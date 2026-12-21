using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class PromptInstructionBuilderTests
{
    [Theory]
    [InlineData(PromptMode.StudySolver, "Study Solver", "FINAL ANSWER", "EXPLANATION / SOLUTION")]
    [InlineData(PromptMode.Translate, "Translate", "TRANSLATION", "NOTES & CONTEXT")]
    [InlineData(PromptMode.CodeExplainer, "Code Explainer", "FIX / SUMMARY", "ROOT CAUSE & DETAILS")]
    [InlineData(PromptMode.Summarize, "Summarize", "KEY TAKEAWAY", "SUMMARY")]
    [InlineData(PromptMode.Custom, "Custom", "RESULT", "DETAILS")]
    public void GetDisplayLabels_ReturnsExpectedLabelsForEachMode(
        PromptMode mode,
        string expectedModeName,
        string expectedPrimaryHeading,
        string expectedSecondaryHeading)
    {
        PromptDisplayLabels labels = PromptInstructionBuilder.GetDisplayLabels(mode);

        Assert.Equal(expectedModeName, labels.ModeName);
        Assert.Equal(expectedPrimaryHeading, labels.PrimaryHeading);
        Assert.Equal(expectedSecondaryHeading, labels.SecondaryHeading);
    }

    [Theory]
    [InlineData(PromptMode.StudySolver)]
    [InlineData(PromptMode.Translate)]
    [InlineData(PromptMode.CodeExplainer)]
    [InlineData(PromptMode.Summarize)]
    [InlineData(PromptMode.Custom)]
    public void BuildOpenAiJsonSystemInstruction_IncludesJsonKeywordAndExampleSchema(PromptMode mode)
    {
        AppSettings settings = new()
        {
            PromptMode = mode,
            TranslateTargetLanguage = "Spanish",
            CustomPrompt = "Extract all dates as ISO-8601."
        };

        string instruction = PromptInstructionBuilder.BuildOpenAiJsonSystemInstruction(settings);

        Assert.Contains("JSON", instruction, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("{\"finalAnswer\": \"...\", \"explanation\": \"...\"}", instruction, StringComparison.Ordinal);
        Assert.Contains("Unicode", instruction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildInstructions_TranslateMode_UsesConfiguredLanguageAndFallsBackToEnglishWhenBlank()
    {
        AppSettings spanish = new()
        {
            PromptMode = PromptMode.Translate,
            TranslateTargetLanguage = "Japanese"
        };
        AppSettings blank = new()
        {
            PromptMode = PromptMode.Translate,
            TranslateTargetLanguage = "   "
        };

        Assert.Contains("Japanese", PromptInstructionBuilder.BuildGeminiSystemInstruction(spanish));
        Assert.Contains("Japanese", PromptInstructionBuilder.BuildOpenAiJsonSystemInstruction(spanish));
        Assert.Contains("Japanese", PromptInstructionBuilder.BuildUserPrompt(spanish));

        Assert.Contains(AppSettings.DefaultTranslateTargetLanguage, PromptInstructionBuilder.BuildGeminiSystemInstruction(blank));
        Assert.Contains(AppSettings.DefaultTranslateTargetLanguage, PromptInstructionBuilder.BuildUserPrompt(blank));
    }

    [Fact]
    public void BuildInstructions_CustomMode_UsesCustomPromptAndFallsBackSafelyWhenBlank()
    {
        AppSettings custom = new()
        {
            PromptMode = PromptMode.Custom,
            CustomPrompt = "List every proper noun."
        };
        AppSettings blank = new()
        {
            PromptMode = PromptMode.Custom,
            CustomPrompt = "  "
        };

        Assert.Contains("List every proper noun.", PromptInstructionBuilder.BuildGeminiSystemInstruction(custom));
        Assert.Contains("List every proper noun.", PromptInstructionBuilder.BuildOpenAiJsonSystemInstruction(custom));
        Assert.Equal("List every proper noun.", PromptInstructionBuilder.BuildUserPrompt(custom));

        Assert.False(string.IsNullOrWhiteSpace(PromptInstructionBuilder.BuildGeminiSystemInstruction(blank)));
        Assert.False(string.IsNullOrWhiteSpace(PromptInstructionBuilder.BuildUserPrompt(blank)));
    }

    [Theory]
    [InlineData(PromptMode.StudySolver, "Solve")]
    [InlineData(PromptMode.Translate, "Translate")]
    [InlineData(PromptMode.CodeExplainer, "code")]
    [InlineData(PromptMode.Summarize, "Summarize")]
    public void BuildUserPrompt_MatchesSelectedModeIntent(PromptMode mode, string expectedFragment)
    {
        AppSettings settings = new() { PromptMode = mode };

        string prompt = PromptInstructionBuilder.BuildUserPrompt(settings);

        Assert.Contains(expectedFragment, prompt, StringComparison.OrdinalIgnoreCase);
    }
}
