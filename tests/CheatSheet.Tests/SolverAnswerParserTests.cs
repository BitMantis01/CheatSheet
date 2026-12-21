using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class SolverAnswerParserTests
{
    [Fact]
    public void ParseStructuredAnswerText_EmbeddedJsonInProse_ExtractsJsonSuccessfully()
    {
        const string text = """
        Here is the solution:
        {"finalAnswer": "x = 5", "explanation": "2x = 10 → x = 5"}
        Hope this helps!
        """;

        SolverResult result = SolverAnswerParser.ParseStructuredAnswerText(text);

        Assert.True(result.IsSuccess);
        Assert.Equal("x = 5", result.FinalAnswer);
        Assert.Equal("2x = 10 → x = 5", result.Explanation);
    }

    [Fact]
    public void ParseStructuredAnswerText_LabeledFinalAnswerAndExplanation_ExtractsSections()
    {
        const string text = """
        Final Answer: 39
        Explanation: 7 × 5 = 35
        Then 4 + 35 = 39.
        """;

        SolverResult result = SolverAnswerParser.ParseStructuredAnswerText(text);

        Assert.True(result.IsSuccess);
        Assert.Equal("39", result.FinalAnswer);
        Assert.Equal("7 × 5 = 35\nThen 4 + 35 = 39.", result.Explanation);
    }

    [Fact]
    public void ParseStructuredAnswerText_CaseInsensitiveMarkdownLabeledSolution_ExtractsSections()
    {
        const string text = """
        **final answer:** √2
        **Solution:**
        Diagonal of unit square is √(1² + 1²) = √2.
        """;

        SolverResult result = SolverAnswerParser.ParseStructuredAnswerText(text);

        Assert.True(result.IsSuccess);
        Assert.Equal("√2", result.FinalAnswer);
        Assert.Equal("Diagonal of unit square is √(1² + 1²) = √2.", result.Explanation);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{}")]
    [InlineData("{\"explanation\":\"missing\"}")]
    [InlineData("not json")]
    public void ParseStructuredAnswerText_EmptyIncompleteOrUnlabeledNonJson_ReturnsInvalidResponse(string input)
    {
        SolverResult result = SolverAnswerParser.ParseStructuredAnswerText(input);

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.InvalidResponse, result.ErrorKind);
    }

    [Fact]
    public void ParseFlexibleAnswerText_PlainReadableText_ReturnsSuccess()
    {
        SolverResult result = SolverAnswerParser.ParseFlexibleAnswerText("  42  ");

        Assert.True(result.IsSuccess);
        Assert.Equal("42", result.FinalAnswer);
        Assert.Equal(string.Empty, result.Explanation);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{}")]
    [InlineData("{\"explanation\":\"missing\"}")]
    [InlineData("{\"finalAnswer\":\"42\"")]
    public void ParseFlexibleAnswerText_EmptyOrMalformedJson_StillReturnsInvalidResponse(string input)
    {
        SolverResult result = SolverAnswerParser.ParseFlexibleAnswerText(input);

        Assert.False(result.IsSuccess);
        Assert.Equal(SolverErrorKind.InvalidResponse, result.ErrorKind);
    }
}
