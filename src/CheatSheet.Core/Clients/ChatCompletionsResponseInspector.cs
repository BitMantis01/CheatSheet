using System.Text.Json;
using CheatSheet.Core.Models;

namespace CheatSheet.Core.Clients;

internal static class ChatCompletionsResponseInspector
{
    public static ChoiceInspection Inspect(string rawResponseJson)
    {
        if (string.IsNullOrWhiteSpace(rawResponseJson))
        {
            return ChoiceInspection.Invalid(SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The AI service returned an empty response."));
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(rawResponseJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return ChoiceInspection.Invalid(SolverResult.Failure(
                    SolverErrorKind.InvalidResponse,
                    "The AI service returned an unexpected JSON structure."));
            }

            return ExtractFirstChoice(document.RootElement);
        }
        catch (JsonException)
        {
            return ChoiceInspection.Invalid(SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The AI service returned malformed JSON."));
        }
    }

    private static ChoiceInspection ExtractFirstChoice(JsonElement root)
    {
        if (!root.TryGetProperty("choices", out JsonElement choicesElement) ||
            choicesElement.ValueKind != JsonValueKind.Array ||
            choicesElement.GetArrayLength() == 0)
        {
            return ChoiceInspection.Invalid(SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The AI response did not contain any answer text."));
        }

        JsonElement firstChoice = choicesElement[0];
        if (firstChoice.ValueKind != JsonValueKind.Object ||
            !firstChoice.TryGetProperty("message", out JsonElement messageElement) ||
            messageElement.ValueKind != JsonValueKind.Object)
        {
            return ChoiceInspection.Invalid(SolverResult.Failure(
                SolverErrorKind.InvalidResponse,
                "The AI response did not contain any answer text."));
        }

        string? content = messageElement.TryGetProperty("content", out JsonElement contentElement) &&
                          contentElement.ValueKind == JsonValueKind.String
            ? contentElement.GetString()
            : null;

        string? finishReason = firstChoice.TryGetProperty("finish_reason", out JsonElement finishReasonElement) &&
                               finishReasonElement.ValueKind == JsonValueKind.String
            ? finishReasonElement.GetString()
            : null;

        bool hasReasoningContent =
            messageElement.TryGetProperty("reasoning_content", out JsonElement reasoningElement) &&
            reasoningElement.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(reasoningElement.GetString());

        return new ChoiceInspection(
            EnvelopeFailure: null,
            Content: content,
            FinishReason: finishReason,
            HasReasoningContent: hasReasoningContent);
    }

    internal readonly record struct ChoiceInspection(
        SolverResult? EnvelopeFailure,
        string? Content,
        string? FinishReason,
        bool HasReasoningContent)
    {
        public static ChoiceInspection Invalid(SolverResult failure) =>
            new(failure, null, null, false);
    }
}
