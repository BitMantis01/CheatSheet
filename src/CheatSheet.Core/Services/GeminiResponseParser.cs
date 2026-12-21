using System.Text;
using System.Text.Json;
using CheatSheet.Core.Models;

namespace CheatSheet.Core.Services;

public static class GeminiResponseParser
{
    private const string ModelOutputStepType = "model_output";
    private const string TextContentType = "text";

    public static SolverResult ParseInteractionResponse(string rawResponseJson)
    {
        if (string.IsNullOrWhiteSpace(rawResponseJson))
        {
            return SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The AI service returned an empty response.");
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(rawResponseJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return SolverResult.Failure(
                    SolverErrorKind.InvalidResponse,
                    "The AI service returned an unexpected JSON structure.");
            }

            string extractedText = ExtractOutputText(document.RootElement);
            return SolverAnswerParser.ParseStructuredAnswerText(extractedText);
        }
        catch (JsonException)
        {
            return SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The AI service returned malformed JSON.");
        }
    }

    private static string ExtractOutputText(JsonElement root)
    {
        if (root.TryGetProperty("steps", out JsonElement stepsElement) &&
            stepsElement.ValueKind == JsonValueKind.Array)
        {
            string stepsText = ExtractTrailingModelOutputText(stepsElement);
            if (!string.IsNullOrWhiteSpace(stepsText))
            {
                return stepsText;
            }
        }

        if (root.TryGetProperty("outputs", out JsonElement outputsElement) &&
            outputsElement.ValueKind == JsonValueKind.Array)
        {
            return ExtractLegacyOutputsText(outputsElement);
        }

        return string.Empty;
    }

    private static string ExtractTrailingModelOutputText(JsonElement steps)
    {
        int count = steps.GetArrayLength();
        int lastModelOutputIndex = FindLastModelOutputIndex(steps, count);
        if (lastModelOutputIndex < 0)
        {
            return string.Empty;
        }

        int firstTrailingIndex = lastModelOutputIndex;
        while (firstTrailingIndex > 0 && IsModelOutputStep(steps[firstTrailingIndex - 1]))
        {
            firstTrailingIndex--;
        }

        StringBuilder builder = new();
        for (int index = firstTrailingIndex; index <= lastModelOutputIndex; index++)
        {
            AppendStepText(steps[index], builder);
        }

        return builder.ToString();
    }

    private static int FindLastModelOutputIndex(JsonElement steps, int count)
    {
        for (int index = count - 1; index >= 0; index--)
        {
            if (IsModelOutputStep(steps[index]))
            {
                return index;
            }
        }

        return -1;
    }

    private static bool IsModelOutputStep(JsonElement step)
    {
        return step.ValueKind == JsonValueKind.Object &&
               step.TryGetProperty("type", out JsonElement typeElement) &&
               typeElement.ValueKind == JsonValueKind.String &&
               string.Equals(typeElement.GetString(), ModelOutputStepType, StringComparison.OrdinalIgnoreCase);
    }

    private static void AppendStepText(JsonElement step, StringBuilder builder)
    {
        if (step.TryGetProperty("content", out JsonElement contentElement))
        {
            AppendContentText(contentElement, builder);
            return;
        }

        if (step.TryGetProperty("text", out JsonElement directText) &&
            directText.ValueKind == JsonValueKind.String)
        {
            builder.Append(directText.GetString());
        }
    }

    private static void AppendContentText(JsonElement contentElement, StringBuilder builder)
    {
        if (contentElement.ValueKind == JsonValueKind.String)
        {
            builder.Append(contentElement.GetString());
            return;
        }

        if (contentElement.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (JsonElement part in contentElement.EnumerateArray())
        {
            if (IsTextContentPart(part) &&
                part.TryGetProperty("text", out JsonElement textElement) &&
                textElement.ValueKind == JsonValueKind.String)
            {
                builder.Append(textElement.GetString());
            }
        }
    }

    private static string ExtractLegacyOutputsText(JsonElement outputs)
    {
        StringBuilder builder = new();
        foreach (JsonElement output in outputs.EnumerateArray())
        {
            if (output.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (output.TryGetProperty("content", out JsonElement contentElement))
            {
                AppendContentText(contentElement, builder);
            }
            else if (IsTextContentPart(output) &&
                     output.TryGetProperty("text", out JsonElement textElement) &&
                     textElement.ValueKind == JsonValueKind.String)
            {
                builder.Append(textElement.GetString());
            }
        }

        return builder.ToString();
    }

    private static bool IsTextContentPart(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!element.TryGetProperty("type", out JsonElement typeElement))
        {
            return true;
        }

        return typeElement.ValueKind == JsonValueKind.String &&
               string.Equals(typeElement.GetString(), TextContentType, StringComparison.OrdinalIgnoreCase);
    }
}
