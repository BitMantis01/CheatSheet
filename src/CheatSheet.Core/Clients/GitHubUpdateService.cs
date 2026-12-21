using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;

namespace CheatSheet.Core.Clients;

public sealed class GitHubUpdateService : IAppUpdateService, IDisposable
{
    private const string GitHubApiBaseUrl = "https://api.github.com";
    private const string GitHubJsonAcceptMediaType = "application/vnd.github+json";
    private const string OctetStreamMediaType = "application/octet-stream";
    private const string GitHubApiVersionHeaderName = "X-GitHub-Api-Version";
    private const string GitHubApiVersion = "2022-11-28";
    private const string PreferredExecutableAssetName = "CheatSheet.exe";
    private const string LogCategory = "Updater";
    private const int MaxRedirects = 5;
    private const int DownloadBufferSize = 81920;

    private static readonly TimeSpan CheckRequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DownloadRequestTimeout = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ISecretProtector _secretProtector;
    private readonly IAppLogger? _logger;
    private readonly HttpClient _httpClient;
    private readonly IDisposable? _ownedHttpClient;
    private bool _disposed;

    public GitHubUpdateService(
        string currentVersion,
        ISecretProtector secretProtector,
        IAppLogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentVersion);
        ArgumentNullException.ThrowIfNull(secretProtector);

        CurrentVersion = currentVersion.Trim();
        _secretProtector = secretProtector;
        _logger = logger;

        // Disable automatic redirects so cross-host asset redirects strip the GitHub Authorization header.
        SocketsHttpHandler handler = new()
        {
            AllowAutoRedirect = false
        };
        HttpClient client = new(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        _httpClient = client;
        _ownedHttpClient = client;
    }

    public GitHubUpdateService(
        string currentVersion,
        ISecretProtector secretProtector,
        HttpClient httpClient,
        IAppLogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentVersion);
        ArgumentNullException.ThrowIfNull(secretProtector);
        ArgumentNullException.ThrowIfNull(httpClient);

        CurrentVersion = currentVersion.Trim();
        _secretProtector = secretProtector;
        _httpClient = httpClient;
        _logger = logger;
    }

    public string CurrentVersion { get; }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(settings);

        if (!TryParseRepository(settings.UpdateRepository, out string owner, out string repo))
        {
            return UpdateCheckResult.Failure(
                UpdateCheckStatus.NotConfigured,
                CurrentVersion,
                "Update repository is not configured. Set a GitHub repository (owner/repo) in Settings -> Updates.");
        }

        string token = _secretProtector.UnprotectOrEmpty(settings.EncryptedGitHubToken).Trim();
        using HttpRequestMessage request = CreateReleaseCheckRequest(owner, repo, token);
        using CancellationTokenSource timeoutCts = CreateLinkedTimeout(cancellationToken, CheckRequestTimeout);

        try
        {
            using HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return await MapErrorResponseAsync(response, token, timeoutCts.Token).ConfigureAwait(false);
            }

            string payloadJson = await response.Content
                .ReadAsStringAsync(timeoutCts.Token)
                .ConfigureAwait(false);

            return ParseReleasePayload(payloadJson, hasToken: !string.IsNullOrEmpty(token));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger?.LogWarning(LogCategory, $"Update check timed out for {owner}/{repo}.");
            return UpdateCheckResult.Failure(
                UpdateCheckStatus.NetworkError,
                CurrentVersion,
                "Update check timed out while contacting GitHub.");
        }
        catch (HttpRequestException ex)
        {
            _logger?.LogWarning(LogCategory, $"Network error checking updates for {owner}/{repo}: {ex.Message}");
            return UpdateCheckResult.Failure(
                UpdateCheckStatus.NetworkError,
                CurrentVersion,
                $"Could not reach GitHub: {ex.Message}");
        }
        catch (JsonException ex)
        {
            _logger?.LogWarning(LogCategory, $"Invalid release JSON from GitHub: {ex.Message}");
            return UpdateCheckResult.Failure(
                UpdateCheckStatus.Error,
                CurrentVersion,
                "Received an invalid release response from GitHub.");
        }
    }

    public async Task<string> DownloadUpdateAsync(
        UpdateCheckResult update,
        AppSettings settings,
        string destinationDirectory,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);

        Uri assetUri = ValidateDownloadTarget(update, out string safeAssetName);
        Directory.CreateDirectory(destinationDirectory);

        string destinationPath = Path.Combine(destinationDirectory, safeAssetName);
        string tempFilePath = Path.Combine(destinationDirectory, $"{safeAssetName}.{Guid.NewGuid():N}.tmp");
        string token = _secretProtector.UnprotectOrEmpty(settings.EncryptedGitHubToken).Trim();

        using CancellationTokenSource timeoutCts = CreateLinkedTimeout(cancellationToken, DownloadRequestTimeout);

        try
        {
            DownloadedAsset downloaded;
            using (HttpResponseMessage response = await SendAssetRequestFollowingRedirectsAsync(
                assetUri,
                token,
                timeoutCts.Token).ConfigureAwait(false))
            {
                downloaded = await StreamAssetAndHashAsync(
                    response,
                    tempFilePath,
                    safeAssetName,
                    update.AssetSizeBytes,
                    progress,
                    timeoutCts.Token).ConfigureAwait(false);
            }

            if (!UpdateScriptGenerator.IsValidPeExecutable(downloaded.HeaderBytes.AsSpan(0, downloaded.HeaderLength)))
            {
                throw new InvalidOperationException(
                    $"Downloaded file '{safeAssetName}' is not a valid Windows executable.");
            }

            if (!string.IsNullOrWhiteSpace(update.ChecksumDownloadUrl))
            {
                progress?.Report(new UpdateDownloadProgress(
                    downloaded.BytesReceived,
                    downloaded.TotalBytes ?? downloaded.BytesReceived,
                    100.0,
                    "Verifying SHA-256 checksum..."));

                await VerifyChecksumAsync(
                    update,
                    safeAssetName,
                    downloaded.Sha256Hex,
                    token,
                    timeoutCts.Token).ConfigureAwait(false);
            }

            File.Move(tempFilePath, destinationPath, overwrite: true);

            progress?.Report(new UpdateDownloadProgress(
                downloaded.BytesReceived,
                downloaded.TotalBytes ?? downloaded.BytesReceived,
                100.0,
                "Download verified and ready to install."));

            _logger?.LogInfo(LogCategory, $"Downloaded and verified update asset '{safeAssetName}' ({downloaded.BytesReceived} bytes).");
            return destinationPath;
        }
        catch
        {
            TryDeleteFile(tempFilePath);
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ownedHttpClient?.Dispose();
    }

    private HttpRequestMessage CreateReleaseCheckRequest(string owner, string repo, string token)
    {
        string endpoint = $"{GitHubApiBaseUrl}/repos/{owner}/{repo}/releases/latest";
        HttpRequestMessage request = new(HttpMethod.Get, endpoint);
        AddStandardGitHubHeaders(request, GitHubJsonAcceptMediaType, token);
        return request;
    }

    private HttpRequestMessage CreateAssetDownloadRequest(Uri uri, string token)
    {
        HttpRequestMessage request = new(HttpMethod.Get, uri);
        AddStandardGitHubHeaders(request, OctetStreamMediaType, token);
        return request;
    }

    private HttpRequestMessage CreateCrossHostRedirectRequest(Uri uri)
    {
        HttpRequestMessage request = new(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("User-Agent", BuildUserAgent());
        return request;
    }

    private void AddStandardGitHubHeaders(HttpRequestMessage request, string acceptMediaType, string token)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", BuildUserAgent());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(acceptMediaType));
        request.Headers.TryAddWithoutValidation(GitHubApiVersionHeaderName, GitHubApiVersion);

        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }

    private string BuildUserAgent() => $"CheatSheet/{CurrentVersion}";

    private async Task<UpdateCheckResult> MapErrorResponseAsync(
        HttpResponseMessage response,
        string token,
        CancellationToken cancellationToken)
    {
        bool hasToken = !string.IsNullOrEmpty(token);
        string responseBody = await ReadBodySafelyAsync(response, cancellationToken).ConfigureAwait(false);

        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                return UpdateCheckResult.Failure(
                    UpdateCheckStatus.AuthenticationRequired,
                    CurrentVersion,
                    "GitHub authentication failed. The configured GitHub token may be invalid or expired. Clear it in Settings -> Updates for public repositories, or provide a token with Contents: Read access for private repositories.");

            case HttpStatusCode.NotFound when !hasToken:
                return UpdateCheckResult.Failure(
                    UpdateCheckStatus.AuthenticationRequired,
                    CurrentVersion,
                    "No published release was found for this repository, or the repository is private or does not exist. For private repositories, add a read-only GitHub token (Contents: Read) in Settings -> Updates.");

            case HttpStatusCode.NotFound:
                return UpdateCheckResult.Failure(
                    UpdateCheckStatus.Error,
                    CurrentVersion,
                    "No published releases found for this repository yet, or token lacks Contents: Read access.");

            case HttpStatusCode.TooManyRequests:
                return UpdateCheckResult.Failure(
                    UpdateCheckStatus.RateLimited,
                    CurrentVersion,
                    "GitHub API rate limit reached. Try again later or add a GitHub token in Settings -> Updates.");

            case HttpStatusCode.Forbidden:
                if (IsRateLimitResponse(response, responseBody))
                {
                    return UpdateCheckResult.Failure(
                        UpdateCheckStatus.RateLimited,
                        CurrentVersion,
                        "GitHub API rate limit exceeded. Try again later or configure a GitHub token in Settings -> Updates.");
                }

                string forbiddenMessage = hasToken
                    ? "GitHub rejected access (HTTP 403). Ensure your read-only GitHub token has Contents: Read permission in Settings -> Updates."
                    : "GitHub rejected access (HTTP 403). If this repository is private, add a read-only GitHub token (Contents: Read) in Settings -> Updates.";

                return UpdateCheckResult.Failure(
                    UpdateCheckStatus.AuthenticationRequired,
                    CurrentVersion,
                    forbiddenMessage);

            default:
                int statusCode = (int)response.StatusCode;
                string detail = ExtractGitHubErrorMessage(responseBody);
                string message = string.IsNullOrWhiteSpace(detail)
                    ? $"GitHub returned HTTP {statusCode}."
                    : $"GitHub returned HTTP {statusCode}: {detail}";

                return UpdateCheckResult.Failure(UpdateCheckStatus.Error, CurrentVersion, message);
        }
    }

    private UpdateCheckResult ParseReleasePayload(string payloadJson, bool hasToken)
    {
        GitHubReleaseDto? release = JsonSerializer.Deserialize<GitHubReleaseDto>(payloadJson, SerializerOptions);
        if (release is null || string.IsNullOrWhiteSpace(release.TagName))
        {
            return UpdateCheckResult.Failure(
                UpdateCheckStatus.Error,
                CurrentVersion,
                "GitHub release response did not include a release tag.");
        }

        if (!AppVersion.TryParse(release.TagName, out AppVersion latestVersion))
        {
            return UpdateCheckResult.Failure(
                UpdateCheckStatus.Error,
                CurrentVersion,
                $"Could not parse release version tag '{release.TagName}'.");
        }

        if (!AppVersion.TryParse(CurrentVersion, out AppVersion currentVersion))
        {
            return UpdateCheckResult.Failure(
                UpdateCheckStatus.Error,
                CurrentVersion,
                $"Current application version '{CurrentVersion}' is not a valid semantic version.");
        }

        string releasePageUrl = release.HtmlUrl ?? string.Empty;
        string releaseName = string.IsNullOrWhiteSpace(release.Name) ? release.TagName : release.Name;
        string releaseNotes = release.Body ?? string.Empty;
        if (latestVersion <= currentVersion)
        {
            return UpdateCheckResult.UpToDate(
                CurrentVersion,
                latestVersion.ToString(),
                release.TagName,
                releasePageUrl,
                releaseName,
                releaseNotes);
        }

        IReadOnlyList<GitHubReleaseAssetDto> assets = release.Assets ?? [];
        GitHubReleaseAssetDto? executableAsset = SelectExecutableAsset(assets);
        if (executableAsset is null)
        {
            return UpdateCheckResult.Failure(
                UpdateCheckStatus.Error,
                CurrentVersion,
                $"Release {release.TagName} does not contain a Windows executable (.exe) asset.");
        }

        string assetDownloadUrl = ResolveAssetDownloadUrl(executableAsset, hasToken);
        if (string.IsNullOrWhiteSpace(assetDownloadUrl))
        {
            return UpdateCheckResult.Failure(
                UpdateCheckStatus.Error,
                CurrentVersion,
                $"Release asset '{executableAsset.Name}' does not have a valid download URL.");
        }

        GitHubReleaseAssetDto? checksumAsset = SelectChecksumAsset(assets, executableAsset.Name);
        string checksumDownloadUrl = checksumAsset is null
            ? string.Empty
            : ResolveAssetDownloadUrl(checksumAsset, hasToken);

        return UpdateCheckResult.Available(
            currentVersion: CurrentVersion,
            latestVersion: latestVersion.ToString(),
            releaseTag: release.TagName,
            releaseName: string.IsNullOrWhiteSpace(release.Name) ? release.TagName : release.Name,
            releaseNotes: release.Body ?? string.Empty,
            releasePageUrl: releasePageUrl,
            assetName: executableAsset.Name,
            assetDownloadUrl: assetDownloadUrl,
            assetSizeBytes: Math.Max(0, executableAsset.Size),
            checksumDownloadUrl: checksumDownloadUrl);
    }

    private async Task<HttpResponseMessage> SendAssetRequestFollowingRedirectsAsync(
        Uri initialUri,
        string token,
        CancellationToken cancellationToken)
    {
        Uri currentUri = initialUri;
        bool sendGitHubAuth = true;

        for (int redirectCount = 0; redirectCount <= MaxRedirects; redirectCount++)
        {
            using HttpRequestMessage request = sendGitHubAuth
                ? CreateAssetDownloadRequest(currentUri, token)
                : CreateCrossHostRedirectRequest(currentUri);

            HttpResponseMessage response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!IsRedirectStatusCode(response.StatusCode))
            {
                if (!response.IsSuccessStatusCode)
                {
                    HttpStatusCode statusCode = response.StatusCode;
                    response.Dispose();
                    throw new HttpRequestException(
                        $"Asset download failed with HTTP {(int)statusCode} ({statusCode}).",
                        inner: null,
                        statusCode: statusCode);
                }

                return response;
            }

            Uri? location = response.Headers.Location;
            response.Dispose();

            if (location is null)
            {
                throw new InvalidOperationException("Redirect response did not include a Location header.");
            }

            Uri nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
            ValidateHttpsUri(nextUri);

            sendGitHubAuth = sendGitHubAuth && ShouldPreserveAuthentication(currentUri, nextUri);
            currentUri = nextUri;
        }

        throw new InvalidOperationException($"Exceeded maximum redirect limit ({MaxRedirects}) while downloading asset.");
    }

    private static async Task<DownloadedAsset> StreamAssetAndHashAsync(
        HttpResponseMessage response,
        string tempFilePath,
        string assetName,
        long fallbackSizeBytes,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        long? totalBytes = response.Content.Headers.ContentLength
            ?? (fallbackSizeBytes > 0 ? fallbackSizeBytes : null);

        progress?.Report(new UpdateDownloadProgress(
            BytesReceived: 0,
            TotalBytes: totalBytes,
            Percentage: totalBytes is > 0 ? 0.0 : null,
            StatusMessage: $"Downloading {assetName}..."));

        byte[] buffer = new byte[DownloadBufferSize];
        byte[] headerBytes = new byte[2];
        int headerLength = 0;
        long bytesReceived = 0;

        using IncrementalHash sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using Stream contentStream = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        await using FileStream fileStream = new(
            tempFilePath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            DownloadBufferSize,
            useAsync: true);

        while (true)
        {
            int bytesRead = await contentStream
                .ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                .ConfigureAwait(false);

            if (bytesRead == 0)
            {
                break;
            }

            if (headerLength < headerBytes.Length)
            {
                int copyCount = Math.Min(headerBytes.Length - headerLength, bytesRead);
                Array.Copy(buffer, 0, headerBytes, headerLength, copyCount);
                headerLength += copyCount;
            }

            await fileStream
                .WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken)
                .ConfigureAwait(false);
            sha256.AppendData(buffer, 0, bytesRead);

            bytesReceived += bytesRead;
            double? percentage = totalBytes is > 0
                ? Math.Clamp((double)bytesReceived * 100.0 / totalBytes.Value, 0.0, 100.0)
                : null;

            progress?.Report(new UpdateDownloadProgress(
                BytesReceived: bytesReceived,
                TotalBytes: totalBytes,
                Percentage: percentage,
                StatusMessage: $"Downloading {assetName}..."));
        }

        await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        string sha256Hex = Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant();

        return new DownloadedAsset(bytesReceived, totalBytes, headerBytes, headerLength, sha256Hex);
    }

    private async Task VerifyChecksumAsync(
        UpdateCheckResult update,
        string assetName,
        string actualSha256Hex,
        string token,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(update.ChecksumDownloadUrl, UriKind.Absolute, out Uri? checksumUri))
        {
            throw new InvalidOperationException("Checksum download URL is invalid.");
        }

        ValidateHttpsUri(checksumUri);

        using HttpResponseMessage response = await SendAssetRequestFollowingRedirectsAsync(
            checksumUri,
            token,
            cancellationToken).ConfigureAwait(false);

        string checksumContent = await response.Content
            .ReadAsStringAsync(cancellationToken)
            .ConfigureAwait(false);

        string? expectedSha256 = UpdateScriptGenerator.ParseExpectedSha256(checksumContent, assetName);
        if (string.IsNullOrEmpty(expectedSha256))
        {
            throw new InvalidOperationException(
                $"Checksum file did not contain a valid SHA-256 entry for '{assetName}'.");
        }

        if (!string.Equals(expectedSha256, actualSha256Hex, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"SHA-256 checksum mismatch for '{assetName}'. Expected {expectedSha256}, but downloaded {actualSha256Hex}.");
        }
    }

    private static Uri ValidateDownloadTarget(UpdateCheckResult update, out string safeAssetName)
    {
        if (string.IsNullOrWhiteSpace(update.AssetDownloadUrl) ||
            !Uri.TryCreate(update.AssetDownloadUrl, UriKind.Absolute, out Uri? assetUri))
        {
            throw new ArgumentException("Update result must contain a valid absolute AssetDownloadUrl.", nameof(update));
        }

        ValidateHttpsUri(assetUri);

        if (string.IsNullOrWhiteSpace(update.AssetName))
        {
            throw new ArgumentException("Update result must contain a non-empty AssetName.", nameof(update));
        }

        safeAssetName = Path.GetFileName(update.AssetName.Trim());
        if (string.IsNullOrWhiteSpace(safeAssetName) ||
            !string.Equals(safeAssetName, update.AssetName.Trim(), StringComparison.Ordinal))
        {
            throw new ArgumentException("Update AssetName must be a plain file name without directory separators.", nameof(update));
        }

        return assetUri;
    }

    private static void ValidateHttpsUri(Uri uri)
    {
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Unsupported URI scheme '{uri.Scheme}'. Only HTTPS URLs are allowed for updates.");
        }
    }

    private static bool TryParseRepository(string? repository, out string owner, out string repo)
    {
        owner = string.Empty;
        repo = string.Empty;

        if (string.IsNullOrWhiteSpace(repository))
        {
            return false;
        }

        string[] parts = repository.Trim().Split('/');
        if (parts.Length != 2)
        {
            return false;
        }

        if (!IsValidGitHubSegment(parts[0]) || !IsValidGitHubSegment(parts[1]))
        {
            return false;
        }

        owner = parts[0];
        repo = parts[1];
        return true;
    }

    private static bool IsValidGitHubSegment(string segment)
    {
        if (string.IsNullOrWhiteSpace(segment) || segment is "." or "..")
        {
            return false;
        }

        foreach (char c in segment)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not '.' and not '_' and not '-')
            {
                return false;
            }
        }

        return true;
    }

    private static GitHubReleaseAssetDto? SelectExecutableAsset(IReadOnlyList<GitHubReleaseAssetDto> assets)
    {
        GitHubReleaseAssetDto? firstExeAsset = null;

        foreach (GitHubReleaseAssetDto asset in assets)
        {
            if (string.IsNullOrWhiteSpace(asset.Name))
            {
                continue;
            }

            if (string.Equals(asset.Name, PreferredExecutableAssetName, StringComparison.OrdinalIgnoreCase))
            {
                return asset;
            }

            if (firstExeAsset is null && asset.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                firstExeAsset = asset;
            }
        }

        return firstExeAsset;
    }

    private static GitHubReleaseAssetDto? SelectChecksumAsset(
        IReadOnlyList<GitHubReleaseAssetDto> assets,
        string executableAssetName)
    {
        string exactChecksumName = $"{executableAssetName}.sha256";
        GitHubReleaseAssetDto? sumsFileAsset = null;
        GitHubReleaseAssetDto? fallbackSha256Asset = null;

        foreach (GitHubReleaseAssetDto asset in assets)
        {
            if (string.IsNullOrWhiteSpace(asset.Name))
            {
                continue;
            }

            if (string.Equals(asset.Name, exactChecksumName, StringComparison.OrdinalIgnoreCase))
            {
                return asset;
            }

            if (sumsFileAsset is null &&
                (string.Equals(asset.Name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(asset.Name, "SHA256SUMS", StringComparison.OrdinalIgnoreCase)))
            {
                sumsFileAsset = asset;
            }

            if (fallbackSha256Asset is null && asset.Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase))
            {
                fallbackSha256Asset = asset;
            }
        }

        return sumsFileAsset ?? fallbackSha256Asset;
    }

    // Authenticated requests use the API asset endpoint (required for private repos);
    // unauthenticated public-repo requests prefer browser_download_url to conserve API rate limit quota.
    private static string ResolveAssetDownloadUrl(GitHubReleaseAssetDto asset, bool hasToken)
    {
        string? preferredUrl = hasToken ? asset.Url : asset.BrowserDownloadUrl;
        string? fallbackUrl = hasToken ? asset.BrowserDownloadUrl : asset.Url;

        if (!string.IsNullOrWhiteSpace(preferredUrl))
        {
            return preferredUrl.Trim();
        }

        return fallbackUrl?.Trim() ?? string.Empty;
    }

    private static bool IsRedirectStatusCode(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static bool ShouldPreserveAuthentication(Uri currentUri, Uri nextUri) =>
        string.Equals(currentUri.Host, nextUri.Host, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(currentUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(nextUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static bool IsRateLimitResponse(HttpResponseMessage response, string responseBody)
    {
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? remainingValues) &&
            remainingValues.Any(v => string.Equals(v.Trim(), "0", StringComparison.Ordinal)))
        {
            return true;
        }

        if (response.Headers.RetryAfter is not null)
        {
            return true;
        }

        return responseBody.Contains("rate limit", StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractGitHubErrorMessage(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return string.Empty;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("message", out JsonElement messageElement) &&
                messageElement.ValueKind == JsonValueKind.String)
            {
                return messageElement.GetString() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
            // Ignore non-JSON error payloads.
        }

        return string.Empty;
    }

    private static async Task<string> ReadBodySafelyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static CancellationTokenSource CreateLinkedTimeout(
        CancellationToken cancellationToken,
        TimeSpan timeout)
    {
        CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        return cts;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of temporary download artifacts.
        }
    }

    private sealed record DownloadedAsset(
        long BytesReceived,
        long? TotalBytes,
        byte[] HeaderBytes,
        int HeaderLength,
        string Sha256Hex);

    private sealed record GitHubReleaseDto(
        [property: JsonPropertyName("tag_name")] string TagName,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("body")] string? Body,
        [property: JsonPropertyName("html_url")] string? HtmlUrl,
        [property: JsonPropertyName("assets")] IReadOnlyList<GitHubReleaseAssetDto>? Assets);

    private sealed record GitHubReleaseAssetDto(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("url")] string? Url,
        [property: JsonPropertyName("browser_download_url")] string? BrowserDownloadUrl,
        [property: JsonPropertyName("size")] long Size);
}
