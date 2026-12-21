namespace CheatSheet.Core.Models;

public enum SolverErrorKind
{
    None,
    MissingApiKey,
    AuthenticationFailed,
    RateLimited,
    ServiceUnavailable,
    NetworkError,
    Timeout,
    InvalidResponse,
    Cancelled,
    Unknown
}

public sealed record SolverResult
{
    private SolverResult(
        bool isSuccess,
        string finalAnswer,
        string explanation,
        SolverErrorKind errorKind,
        string errorMessage,
        string modelUsed)
    {
        IsSuccess = isSuccess;
        FinalAnswer = finalAnswer;
        Explanation = explanation;
        ErrorKind = errorKind;
        ErrorMessage = errorMessage;
        ModelUsed = modelUsed;
    }

    public bool IsSuccess { get; }
    public string FinalAnswer { get; }
    public string Explanation { get; }
    public SolverErrorKind ErrorKind { get; }
    public string ErrorMessage { get; }
    public string ModelUsed { get; init; } = string.Empty;
    public bool UsedFallback { get; init; }

    public static SolverResult Success(string finalAnswer, string explanation, string modelUsed = "") =>
        new(
            isSuccess: true,
            finalAnswer: finalAnswer ?? string.Empty,
            explanation: explanation ?? string.Empty,
            errorKind: SolverErrorKind.None,
            errorMessage: string.Empty,
            modelUsed: modelUsed ?? string.Empty);

    public static SolverResult Failure(SolverErrorKind errorKind, string errorMessage, string modelUsed = "")
    {
        if (errorKind == SolverErrorKind.None)
        {
            throw new ArgumentException("Failure result must specify a non-None error kind.", nameof(errorKind));
        }

        return new SolverResult(
            isSuccess: false,
            finalAnswer: string.Empty,
            explanation: string.Empty,
            errorKind: errorKind,
            errorMessage: errorMessage ?? string.Empty,
            modelUsed: modelUsed ?? string.Empty);
    }
}
