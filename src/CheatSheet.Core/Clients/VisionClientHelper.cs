using System.Net;
using System.Text.Json;
using CheatSheet.Core.Models;

namespace CheatSheet.Core.Clients;

internal static class VisionClientHelper
{
    public static async Task<HttpCallOutcome> SendAsync(
        HttpClient httpClient,
        HttpRequestMessage request,
        string providerName,
        string modelName,
        CancellationToken cancellationToken,
        TimeSpan requestTimeout)
    {
        using CancellationTokenSource? timeoutCts = CreateTimeoutCancellationSource(requestTimeout);
        using CancellationTokenSource? linkedCts = timeoutCts is not null
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token)
            : null;
        CancellationToken effectiveToken = linkedCts?.Token ?? cancellationToken;

        try
        {
            using HttpResponseMessage response = await httpClient
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, effectiveToken)
                .ConfigureAwait(false);

            string responseBody = await response.Content
                .ReadAsStringAsync(effectiveToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return HttpCallOutcome.Failed(
                    MapHttpError(providerName, modelName, response.StatusCode, response.ReasonPhrase, responseBody),
                    response.StatusCode);
            }

            return HttpCallOutcome.Succeeded(responseBody, response.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return HttpCallOutcome.Failed(SolverResult.Failure(
                SolverErrorKind.Cancelled,
                "Request was cancelled.",
                modelName));
        }
        catch (OperationCanceledException)
        {
            return HttpCallOutcome.Failed(SolverResult.Failure(
                SolverErrorKind.Timeout,
                $"The request to {providerName} timed out. Please try again.",
                modelName));
        }
        catch (HttpRequestException)
        {
            return HttpCallOutcome.Failed(SolverResult.Failure(
                SolverErrorKind.NetworkError,
                $"Unable to reach the {providerName} API. Check your internet connection and try again.",
                modelName));
        }
    }

    public static async Task<SolverResult> SendAndParseAsync(
        HttpClient httpClient,
        HttpRequestMessage request,
        string providerName,
        string modelName,
        Func<string, SolverResult> parseSuccessResponse,
        CancellationToken cancellationToken,
        TimeSpan requestTimeout)
    {
        HttpCallOutcome outcome = await SendAsync(
            httpClient,
            request,
            providerName,
            modelName,
            cancellationToken,
            requestTimeout).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return outcome.FailureResult!;
        }

        SolverResult parsedResult = parseSuccessResponse(outcome.ResponseBody);
        return parsedResult with { ModelUsed = modelName };
    }

    private static CancellationTokenSource? CreateTimeoutCancellationSource(TimeSpan requestTimeout)
    {
        if (requestTimeout == Timeout.InfiniteTimeSpan)
        {
            return null;
        }

        return new CancellationTokenSource(requestTimeout);
    }

    internal readonly record struct HttpCallOutcome(
        bool IsSuccess,
        string ResponseBody,
        SolverResult? FailureResult,
        HttpStatusCode? StatusCode = null)
    {
        public static HttpCallOutcome Succeeded(string responseBody, HttpStatusCode statusCode = HttpStatusCode.OK) =>
            new(true, responseBody, null, statusCode);

        public static HttpCallOutcome Failed(SolverResult failureResult, HttpStatusCode? statusCode = null) =>
            new(false, string.Empty, failureResult, statusCode);
    }

    public static string FormatThinkingLevel(ThinkingLevel thinkingLevel) =>
        thinkingLevel switch
        {
            ThinkingLevel.Low => "low",
            ThinkingLevel.Medium => "medium",
            ThinkingLevel.High => "high",
            _ => "low"
        };

    public static SolverResult MapHttpError(
        string providerName,
        string modelName,
        HttpStatusCode statusCode,
        string? reasonPhrase,
        string responseBody)
    {
        return statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => SolverResult.Failure(
                SolverErrorKind.AuthenticationFailed,
                $"{providerName} API authentication failed. Verify your API key in Settings.",
                modelName),
            HttpStatusCode.TooManyRequests => SolverResult.Failure(
                SolverErrorKind.RateLimited,
                $"{providerName} API rate limit reached. Wait a moment and try again.",
                modelName),
            HttpStatusCode.NotFound => SolverResult.Failure(
                SolverErrorKind.Unknown,
                FormatNotFoundError(providerName, responseBody),
                modelName),
            HttpStatusCode.RequestTimeout => SolverResult.Failure(
                SolverErrorKind.Timeout,
                $"The {providerName} API request timed out. Please try again.",
                modelName),
            HttpStatusCode.InternalServerError or
            HttpStatusCode.BadGateway or
            HttpStatusCode.ServiceUnavailable or
            HttpStatusCode.GatewayTimeout => SolverResult.Failure(
                SolverErrorKind.ServiceUnavailable,
                FormatServiceUnavailableError(providerName, statusCode, responseBody),
                modelName),
            _ => SolverResult.Failure(
                SolverErrorKind.Unknown,
                FormatUnexpectedApiError(providerName, statusCode, reasonPhrase, responseBody),
                modelName)
        };
    }

    private static string FormatNotFoundError(string providerName, string responseBody)
    {
        string detail = ExtractApiErrorDetail(responseBody);
        return string.IsNullOrWhiteSpace(detail)
            ? $"{providerName} model or endpoint not found (404). Check your model name and base URL in Settings."
            : $"{providerName} model or endpoint not found (404): {detail}";
    }

    private static string FormatServiceUnavailableError(
        string providerName,
        HttpStatusCode statusCode,
        string responseBody)
    {
        string detail = ExtractApiErrorDetail(responseBody);
        if (statusCode == HttpStatusCode.ServiceUnavailable)
        {
            return string.IsNullOrWhiteSpace(detail)
                ? "High demand / service temporarily unavailable (503)."
                : $"High demand / service temporarily unavailable (503): {detail}";
        }

        return string.IsNullOrWhiteSpace(detail)
            ? $"{providerName} service temporarily unavailable ({(int)statusCode})."
            : $"{providerName} service temporarily unavailable ({(int)statusCode}): {detail}";
    }

    private static string FormatUnexpectedApiError(
        string providerName,
        HttpStatusCode statusCode,
        string? reasonPhrase,
        string responseBody)
    {
        string detail = ExtractApiErrorDetail(responseBody);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            return $"{providerName} API error ({(int)statusCode}): {detail}";
        }

        string fallbackReason = string.IsNullOrWhiteSpace(reasonPhrase)
            ? statusCode.ToString()
            : reasonPhrase;

        return $"{providerName} API error ({(int)statusCode}): {fallbackReason}";
    }

    private static string ExtractApiErrorDetail(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return string.Empty;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(responseBody);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            if (document.RootElement.TryGetProperty("error", out JsonElement errorElement) &&
                errorElement.ValueKind == JsonValueKind.Object &&
                errorElement.TryGetProperty("message", out JsonElement messageElement) &&
                messageElement.ValueKind == JsonValueKind.String)
            {
                return messageElement.GetString()?.Trim() ?? string.Empty;
            }

            if (document.RootElement.TryGetProperty("message", out JsonElement topMessage) &&
                topMessage.ValueKind == JsonValueKind.String)
            {
                return topMessage.GetString()?.Trim() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
            return string.Empty;
        }

        return string.Empty;
    }
}
