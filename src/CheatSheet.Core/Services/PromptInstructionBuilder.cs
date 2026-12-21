using CheatSheet.Core.Models;

namespace CheatSheet.Core.Services;

public static class PromptInstructionBuilder
{
    private const string FormattingRule =
        "Use clean Unicode math symbols (×, ÷, ², √, →, ≠, ≤, ≥, π) and never use raw LaTeX backslashes or markdown formatting.";

    private const string FallbackCustomPrompt =
        "Analyze the content shown in the image and provide the clearest, most helpful answer.";

    public static PromptDisplayLabels GetDisplayLabels(PromptMode mode) =>
        mode switch
        {
            PromptMode.StudySolver => new("Study Solver", "FINAL ANSWER", "EXPLANATION / SOLUTION"),
            PromptMode.Translate => new("Translate", "TRANSLATION", "NOTES & CONTEXT"),
            PromptMode.CodeExplainer => new("Code Explainer", "FIX / SUMMARY", "ROOT CAUSE & DETAILS"),
            PromptMode.Summarize => new("Summarize", "KEY TAKEAWAY", "SUMMARY"),
            PromptMode.Custom => new("Custom", "RESULT", "DETAILS"),
            _ => new("Study Solver", "FINAL ANSWER", "EXPLANATION / SOLUTION")
        };

    public static string BuildGeminiSystemInstruction(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string directive = BuildModeDirective(settings);
        return $"{directive} Return JSON with finalAnswer and explanation fields. {FormattingRule}";
    }

    public static string BuildOpenAiJsonSystemInstruction(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string directive = BuildModeDirective(settings);
        return $"{directive} Respond with a valid JSON object matching this format: {{\"finalAnswer\": \"...\", \"explanation\": \"...\"}}. {FormattingRule}";
    }

    public static string BuildUserPrompt(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return settings.PromptMode switch
        {
            PromptMode.StudySolver =>
                "Solve the question shown in this image and return the final answer and step-by-step explanation.",
            PromptMode.Translate =>
                $"Translate all readable text shown in this image into {ResolveTargetLanguage(settings.TranslateTargetLanguage)} and provide brief context or nuance notes.",
            PromptMode.CodeExplainer =>
                "Explain the code or error shown in this image, providing the concise fix or summary and root cause details.",
            PromptMode.Summarize =>
                "Summarize the content shown in this image with a single key takeaway and concise supporting points.",
            PromptMode.Custom =>
                ResolveCustomPrompt(settings.CustomPrompt),
            _ =>
                "Solve the question shown in this image and return the final answer and step-by-step explanation."
        };
    }

    private static string BuildModeDirective(AppSettings settings)
    {
        return settings.PromptMode switch
        {
            PromptMode.StudySolver =>
                "You are a concise, accurate tutor and problem solver. Carefully read the question shown in the image and solve it accurately. " +
                "Put only the direct final answer in finalAnswer and a brief, clear step-by-step walkthrough in explanation.",
            PromptMode.Translate =>
                $"You are a precise, natural translator. Read the text shown in the image and translate it into {ResolveTargetLanguage(settings.TranslateTargetLanguage)}. " +
                "Put the direct translation in finalAnswer and brief grammar, idiom, or context notes in explanation.",
            PromptMode.CodeExplainer =>
                "You are a senior software engineer reviewing a screenshot of code, logs, or errors. " +
                "Put the concise fix or one-line summary in finalAnswer and the root cause and technical details in explanation.",
            PromptMode.Summarize =>
                "You are a concise editor who distills visual text accurately. " +
                "Put the single most important takeaway in finalAnswer and a brief bullet-free summary of key points in explanation.",
            PromptMode.Custom =>
                $"Follow the user's custom instruction carefully: {ResolveCustomPrompt(settings.CustomPrompt)} " +
                "Put the direct result in finalAnswer and supporting details in explanation.",
            _ =>
                "You are a concise, accurate tutor and problem solver. Carefully read the question shown in the image and solve it accurately. " +
                "Put only the direct final answer in finalAnswer and a brief, clear step-by-step walkthrough in explanation."
        };
    }

    private static string ResolveTargetLanguage(string? targetLanguage) =>
        string.IsNullOrWhiteSpace(targetLanguage)
            ? AppSettings.DefaultTranslateTargetLanguage
            : targetLanguage.Trim();

    private static string ResolveCustomPrompt(string? customPrompt) =>
        string.IsNullOrWhiteSpace(customPrompt)
            ? FallbackCustomPrompt
            : customPrompt.Trim();
}
