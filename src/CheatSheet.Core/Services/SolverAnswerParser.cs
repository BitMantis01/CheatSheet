using System.Text;
using System.Text.Json;
using CheatSheet.Core.Models;

namespace CheatSheet.Core.Services;

public static class SolverAnswerParser
{
    private const string CodeFencePrefix = "```";

    public static SolverResult ParseStructuredAnswerText(string? rawAnswerText)
    {
        if (string.IsNullOrWhiteSpace(rawAnswerText))
        {
            return SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The AI response did not contain any answer text.");
        }

        string stripped = StripMarkdownCodeFence(rawAnswerText);
        if (string.IsNullOrWhiteSpace(stripped))
        {
            return SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The AI response did not contain structured JSON.");
        }

        if (TryParseJsonPayload(stripped, out SolverResult jsonResult))
        {
            return jsonResult;
        }

        if (TryParseEmbeddedJsonObject(stripped, out SolverResult embeddedJsonResult))
        {
            return embeddedJsonResult;
        }

        if (TryParseLabeledSections(stripped, out SolverResult labeledResult))
        {
            return labeledResult;
        }

        return SolverResult.Failure(
            SolverErrorKind.InvalidResponse,
            "The AI service returned malformed JSON.");
    }

    public static SolverResult ParseFlexibleAnswerText(string? rawAnswerText)
    {
        SolverResult structuredResult = ParseStructuredAnswerText(rawAnswerText);
        if (structuredResult.IsSuccess || string.IsNullOrWhiteSpace(rawAnswerText))
        {
            return structuredResult;
        }

        string stripped = StripMarkdownCodeFence(rawAnswerText);
        if (string.IsNullOrWhiteSpace(stripped) || LooksLikeJsonPayload(stripped))
        {
            return structuredResult;
        }

        return SolverResult.Success(stripped, string.Empty);
    }

    internal static string StripMarkdownCodeFence(string text)
    {
        string trimmed = text.Trim();
        if (!trimmed.StartsWith(CodeFencePrefix, StringComparison.Ordinal))
        {
            return trimmed;
        }

        int firstNewLineIndex = trimmed.IndexOf('\n');
        if (firstNewLineIndex < 0)
        {
            return trimmed;
        }

        string withoutOpeningFence = trimmed[(firstNewLineIndex + 1)..].Trim();
        if (withoutOpeningFence.EndsWith(CodeFencePrefix, StringComparison.Ordinal))
        {
            return withoutOpeningFence[..^CodeFencePrefix.Length].Trim();
        }

        return withoutOpeningFence;
    }

    private static bool TryParseJsonPayload(string jsonText, out SolverResult result)
    {
        try
        {
            using JsonDocument answerDocument = JsonDocument.Parse(jsonText);
            if (answerDocument.RootElement.ValueKind != JsonValueKind.Object)
            {
                result = SolverResult.Failure(
                    SolverErrorKind.InvalidResponse,
                    "The AI response JSON was not an object.");
                return true;
            }

            string? finalAnswer = ReadScalarProperty(answerDocument.RootElement, "finalAnswer");
            if (string.IsNullOrWhiteSpace(finalAnswer))
            {
                result = SolverResult.Failure(
                    SolverErrorKind.InvalidResponse,
                    "The AI response did not include a final answer.");
                return true;
            }

            string explanation = ReadScalarProperty(answerDocument.RootElement, "explanation") ?? string.Empty;
            result = SolverResult.Success(finalAnswer.Trim(), explanation.Trim());
            return true;
        }
        catch (JsonException)
        {
            result = default!;
            return false;
        }
    }

    private static bool TryParseEmbeddedJsonObject(string text, out SolverResult result)
    {
        int startIndex = text.IndexOf('{');
        int endIndex = text.LastIndexOf('}');
        if (startIndex < 0 || endIndex <= startIndex)
        {
            result = default!;
            return false;
        }

        string candidate = text[startIndex..(endIndex + 1)];
        return TryParseJsonPayload(candidate, out result) && result.IsSuccess;
    }

    private static bool TryParseLabeledSections(string text, out SolverResult result)
    {
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal)
                             .Replace('\r', '\n')
                             .Split('\n');

        StringBuilder answerBuilder = new();
        StringBuilder explanationBuilder = new();
        SectionKind currentSection = SectionKind.None;
        bool hasAnswerSection = false;

        foreach (string rawLine in lines)
        {
            if (TryMatchSectionHeader(rawLine, out SectionKind matchedSection, out string inlineRemainder))
            {
                currentSection = matchedSection;
                if (matchedSection == SectionKind.Answer)
                {
                    hasAnswerSection = true;
                    AppendSectionLine(answerBuilder, inlineRemainder);
                }
                else
                {
                    AppendSectionLine(explanationBuilder, inlineRemainder);
                }

                continue;
            }

            if (currentSection == SectionKind.Answer)
            {
                AppendSectionLine(answerBuilder, rawLine);
            }
            else if (currentSection == SectionKind.Explanation)
            {
                AppendSectionLine(explanationBuilder, rawLine);
            }
        }

        string finalAnswer = answerBuilder.ToString().Trim();
        if (!hasAnswerSection || string.IsNullOrWhiteSpace(finalAnswer))
        {
            result = default!;
            return false;
        }

        result = SolverResult.Success(finalAnswer, explanationBuilder.ToString().Trim());
        return true;
    }

    private static bool TryMatchSectionHeader(
        string rawLine,
        out SectionKind section,
        out string remainder)
    {
        string cleaned = rawLine.Trim().TrimStart('#').Trim();
        cleaned = cleaned.Replace("**", string.Empty, StringComparison.Ordinal).Trim();

        if (TryMatchPrefix(cleaned, "final answer:", out remainder) ||
            TryMatchPrefix(cleaned, "finalanswer:", out remainder) ||
            TryMatchPrefix(cleaned, "answer:", out remainder))
        {
            section = SectionKind.Answer;
            return true;
        }

        if (TryMatchPrefix(cleaned, "explanation:", out remainder) ||
            TryMatchPrefix(cleaned, "solution:", out remainder))
        {
            section = SectionKind.Explanation;
            return true;
        }

        section = SectionKind.None;
        remainder = string.Empty;
        return false;
    }

    private static bool TryMatchPrefix(string line, string labelPrefix, out string remainder)
    {
        if (!line.StartsWith(labelPrefix, StringComparison.OrdinalIgnoreCase))
        {
            remainder = string.Empty;
            return false;
        }

        remainder = line[labelPrefix.Length..].Trim();
        return true;
    }

    private static void AppendSectionLine(StringBuilder builder, string line)
    {
        if (builder.Length == 0 && string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.Append('\n');
        }

        builder.Append(line.TrimEnd());
    }

    private static bool LooksLikeJsonPayload(string text) =>
        text.StartsWith('{') || text.StartsWith('[');

    private static string? ReadScalarProperty(JsonElement obj, string propertyName)
    {
        foreach (JsonProperty property in obj.EnumerateObject())
        {
            if (!string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString(),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => property.Value.GetRawText(),
                _ => null
            };
        }

        return null;
    }

    private enum SectionKind
    {
        None,
        Answer,
        Explanation
    }
}
