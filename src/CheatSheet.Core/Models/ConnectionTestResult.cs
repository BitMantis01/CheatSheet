namespace CheatSheet.Core.Models;

public sealed record ConnectionTestResult(
    bool IsSuccess,
    string ModelName,
    long LatencyMs,
    string Message)
{
    public static ConnectionTestResult Success(string modelName, long latencyMs, string message) =>
        new(true, modelName ?? string.Empty, latencyMs, message ?? string.Empty);

    public static ConnectionTestResult Failure(string modelName, long latencyMs, string message) =>
        new(false, modelName ?? string.Empty, latencyMs, message ?? string.Empty);
}
