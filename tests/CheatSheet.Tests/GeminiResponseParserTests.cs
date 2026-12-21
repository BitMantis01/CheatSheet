using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class GeminiResponseParserTests
{
    [Fact]
    public void ParseInteractionResponse_ValidModelOutputStep_ReturnsSuccess()
    {
        const string json = """
        {
          "id": "int_123",
          "steps": [
            {
              "type": "thought",
              "content": [{ "type": "text", "text": "Multiply 7 by 5 first, then add 4." }]
            },
            {
              "type": "model_output",
              "content": [
                {
                  "type": "text",
                  "text": "{\"finalAnswer\":\"39\",\"explanation\":\"7 × 5 = 35, then 4 + 35 = 39.\"}"
                }
              ]
            }
          ]
        }
        """;

        SolverResult result = GeminiResponseParser.ParseInteractionResponse(json);

        Assert.True(result.IsSuccess);
        Assert.Equal("39", result.FinalAnswer);
        Assert.Equal("7 × 5 = 35, then 4 + 35 = 39.", result.Explanation);
        Assert.Equal(SolverErrorKind.None, result.ErrorKind);
    }

    [Fact]
    public void ParseInteractionResponse_TrailingConsecutiveModelOutputSteps_UsesOnlyTrailingRun()
    {
        const string json = """
        {
          "steps": [
            {
              "type": "model_output",
              "content": [{ "type": "text", "text": "ignored earlier output" }]
            },
            {
              "type": "tool_call",
              "name": "calculator"
            },
            {
              "type": "model_output",
              "content": [{ "type": "text", "text": "{\"finalAnswer\":\"x = 4\"," }]
            },
            {
              "type": "model_output",
              "content": [{ "type": "text", "text": "\"explanation\":\"2x = 8 → x = 4\"}" }]
            }
          ]
        }
        """;

        SolverResult result = GeminiResponseParser.ParseInteractionResponse(json);

        Assert.True(result.IsSuccess);
        Assert.Equal("x = 4", result.FinalAnswer);
        Assert.Equal("2x = 8 → x = 4", result.Explanation);
    }

    [Fact]
    public void ParseInteractionResponse_MarkdownCodeFenceWrappedJson_StripsFencesAndParses()
    {
        const string json = """
        {
          "steps": [
            {
              "type": "model_output",
              "content": [
                {
                  "type": "text",
                  "text": "```json\n{\"finalAnswer\": \"√2\", \"explanation\": \"Diagonal of unit square is √(1² + 1²) = √2.\"}\n```"
                }
              ]
            }
          ]
        }
        """;

        SolverResult result = GeminiResponseParser.ParseInteractionResponse(json);

        Assert.True(result.IsSuccess);
        Assert.Equal("√2", result.FinalAnswer);
        Assert.Equal("Diagonal of unit square is √(1² + 1²) = √2.", result.Explanation);
    }

    [Fact]
    public void ParseInteractionResponse_LegacyOutputsFallback_ReturnsSuccess()
    {
        const string json = """
        {
          "outputs": [
            {
              "type": "text",
              "text": "{\"finalAnswer\":\"42\",\"explanation\":\"6 × 7 = 42\"}"
            }
          ]
        }
        """;

        SolverResult result = GeminiResponseParser.ParseInteractionResponse(json);

        Assert.True(result.IsSuccess);
        Assert.Equal("42", result.FinalAnswer);
        Assert.Equal("6 × 7 = 42", result.Explanation);
    }

    [Fact]
    public void ParseInteractionResponse_MissingExplanationField_SucceedsWithEmptyExplanation()
    {
        const string json = """
        {
          "steps": [
            {
              "type": "model_output",
              "content": [{ "type": "text", "text": "{\"finalAnswer\":\"True\"}" }]
            }
          ]
        }
        """;

        SolverResult result = GeminiResponseParser.ParseInteractionResponse(json);

        Assert.True(result.IsSuccess);
        Assert.Equal("True", result.FinalAnswer);
        Assert.Equal(string.Empty, result.Explanation);
    }

    [Fact]
    public void ParseInteractionResponse_NumericFinalAnswer_ConvertsToString()
    {
        const string json = """
        {
          "steps": [
            {
              "type": "model_output",
              "content": [{ "type": "text", "text": "{\"finalAnswer\":39,\"explanation\":\"Order of operations\"}" }]
            }
          ]
        }
        """;

        SolverResult result = GeminiResponseParser.ParseInteractionResponse(json);

        Assert.True(result.IsSuccess);
        Assert.Equal("39", result.FinalAnswer);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not valid json")]
    [InlineData("{}")]
    [InlineData("{\"steps\":[]}")]
    [InlineData("{\"steps\":[{\"type\":\"thought\",\"content\":[{\"type\":\"text\",\"text\":\"only thinking\"}]}]}")]
    [InlineData("{\"steps\":[{\"type\":\"model_output\",\"content\":[{\"type\":\"text\",\"text\":\"not json inside\"}]}]}")]
    [InlineData("{\"steps\":[{\"type\":\"model_output\",\"content\":[{\"type\":\"text\",\"text\":\"{\\\"finalAnswer\\\":\\\"\\\",\\\"explanation\\\":\\\"none\\\"}\"}]}]}")]
    [InlineData("{\"steps\":[{\"type\":\"model_output\",\"content\":[{\"type\":\"text\",\"text\":\"{\\\"explanation\\\":\\\"missing answer\\\"}\"}]}]}")]
    public void ParseInteractionResponse_InvalidOrIncompletePayload_ReturnsInvalidResponseFailure(string payload)
    {
        SolverResult result = GeminiResponseParser.ParseInteractionResponse(payload);

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.InvalidResponse, result.ErrorKind);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }
}
