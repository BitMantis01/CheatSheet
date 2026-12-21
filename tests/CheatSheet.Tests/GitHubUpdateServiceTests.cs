using System.Net;
using System.Security.Cryptography;
using System.Text;
using CheatSheet.Core.Clients;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using Xunit;

namespace CheatSheet.Tests;

public sealed class GitHubUpdateServiceTests
{
    private const string SampleRepository = "octocat/CheatSheet";

    [Fact]
    public async Task CheckForUpdatesAsync_NewerRelease_ReturnsAvailableWithApiAssetAndChecksumUrls()
    {
        const string releaseJson = """
        {
          "tag_name": "v1.1.0",
          "name": "CheatSheet v1.1.0",
          "body": "- Added self-updater\n- Bug fixes",
          "html_url": "https://github.com/octocat/CheatSheet/releases/tag/v1.1.0",
          "assets": [
            {
              "name": "OtherTool.exe",
              "url": "https://api.github.com/repos/octocat/CheatSheet/releases/assets/100",
              "browser_download_url": "https://github.com/octocat/CheatSheet/releases/download/v1.1.0/OtherTool.exe",
              "size": 1024
            },
            {
              "name": "CheatSheet.exe",
              "url": "https://api.github.com/repos/octocat/CheatSheet/releases/assets/101",
              "browser_download_url": "https://github.com/octocat/CheatSheet/releases/download/v1.1.0/CheatSheet.exe",
              "size": 52428800
            },
            {
              "name": "CheatSheet.exe.sha256",
              "url": "https://api.github.com/repos/octocat/CheatSheet/releases/assets/102",
              "browser_download_url": "https://github.com/octocat/CheatSheet/releases/download/v1.1.0/CheatSheet.exe.sha256",
              "size": 84
            }
          ]
        }
        """;

        HttpRequestMessage? capturedRequest = null;
        StubHttpMessageHandler handler = new((request, _) =>
        {
            capturedRequest = request;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, releaseJson));
        });

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        AppSettings settings = new()
        {
            UpdateRepository = SampleRepository,
            EncryptedGitHubToken = "enc:test-token-alpha"
        };

        UpdateCheckResult result = await service.CheckForUpdatesAsync(settings);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal("1.0.0", result.CurrentVersion);
        Assert.Equal("1.1.0", result.LatestVersion);
        Assert.Equal("v1.1.0", result.ReleaseTag);
        Assert.Equal("CheatSheet v1.1.0", result.ReleaseName);
        Assert.Contains("Added self-updater", result.ReleaseNotes);
        Assert.Equal("https://github.com/octocat/CheatSheet/releases/tag/v1.1.0", result.ReleasePageUrl);
        Assert.Equal("CheatSheet.exe", result.AssetName);
        Assert.Equal("https://api.github.com/repos/octocat/CheatSheet/releases/assets/101", result.AssetDownloadUrl);
        Assert.Equal(52428800, result.AssetSizeBytes);
        Assert.Equal("https://api.github.com/repos/octocat/CheatSheet/releases/assets/102", result.ChecksumDownloadUrl);

        Assert.NotNull(capturedRequest);
        Assert.Equal("https://api.github.com/repos/octocat/CheatSheet/releases/latest", capturedRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer", capturedRequest.Headers.Authorization?.Scheme);
        Assert.Equal("test-token-alpha", capturedRequest.Headers.Authorization?.Parameter);
        Assert.Contains("CheatSheet/1.0.0", capturedRequest.Headers.UserAgent.ToString());
        Assert.Contains(capturedRequest.Headers.Accept, a => a.MediaType == "application/vnd.github+json");
        Assert.True(capturedRequest.Headers.TryGetValues("X-GitHub-Api-Version", out IEnumerable<string>? apiVersions));
        Assert.Equal("2022-11-28", Assert.Single(apiVersions!));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_SameVersion_ReturnsUpToDate()
    {
        const string releaseJson = """
        {
          "tag_name": "v1.0.0",
          "name": "v1.0.0",
          "body": "",
          "html_url": "https://github.com/octocat/CheatSheet/releases/tag/v1.0.0",
          "assets": []
        }
        """;

        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, releaseJson)));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository
        });

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.Equal("1.0.0", result.CurrentVersion);
        Assert.Equal("1.0.0", result.LatestVersion);
        Assert.Equal("v1.0.0", result.ReleaseTag);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_SameVersion_PreservesReleaseNotes()
    {
        const string releaseJson = """
        {
          "tag_name": "v1.0.1",
          "name": "CheatSheet v1.0.1",
          "body": "## Highlights\n- Improved overlay speed",
          "html_url": "https://github.com/octocat/CheatSheet/releases/tag/v1.0.1",
          "assets": []
        }
        """;

        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, releaseJson)));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.1", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository
        });

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.Equal("CheatSheet v1.0.1", result.ReleaseName);
        Assert.Contains("Improved overlay speed", result.ReleaseNotes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("invalid-repo")]
    [InlineData("https://github.com/octocat/CheatSheet")]
    [InlineData("owner/repo/extra")]
    public async Task CheckForUpdatesAsync_InvalidRepository_ReturnsNotConfiguredWithoutNetworkCall(string repository)
    {
        int callCount = 0;
        StubHttpMessageHandler handler = new((_, _) =>
        {
            callCount++;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, "{}"));
        });

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = repository
        });

        Assert.Equal(UpdateCheckStatus.NotConfigured, result.Status);
        Assert.Equal(0, callCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "")]
    [InlineData(HttpStatusCode.Unauthorized, "enc:bad_token")]
    [InlineData(HttpStatusCode.NotFound, "")]
    public async Task CheckForUpdatesAsync_UnauthorizedOrAnonymousNotFound_ReturnsAuthenticationRequired(
        HttpStatusCode statusCode,
        string encryptedToken)
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(statusCode, """{"message":"Not Found"}""")));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository,
            EncryptedGitHubToken = encryptedToken
        });

        Assert.Equal(UpdateCheckStatus.AuthenticationRequired, result.Status);
        Assert.Contains("Contents: Read", result.ErrorMessage);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_AnonymousNotFound_ExplainsNoReleaseOrPrivateRepo()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.NotFound, """{"message":"Not Found"}""")));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository,
            EncryptedGitHubToken = string.Empty
        });

        Assert.Equal(UpdateCheckStatus.AuthenticationRequired, result.Status);
        Assert.Contains("No published release", result.ErrorMessage);
        Assert.Contains("private", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_Unauthorized_SuggestsClearingTokenForPublicRepos()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.Unauthorized, """{"message":"Bad credentials"}""")));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository,
            EncryptedGitHubToken = "enc:test-expired-token"
        });

        Assert.Equal(UpdateCheckStatus.AuthenticationRequired, result.Status);
        Assert.Contains("Clear it", result.ErrorMessage);
        Assert.Contains("public repositories", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_UnauthenticatedPublicRepo_PrefersBrowserDownloadUrlAndOmitsAuth()
    {
        const string releaseJson = """
        {
          "tag_name": "v1.2.0",
          "name": "CheatSheet v1.2.0",
          "body": "Public release",
          "html_url": "https://github.com/octocat/CheatSheet/releases/tag/v1.2.0",
          "assets": [
            {
              "name": "CheatSheet.exe",
              "url": "https://api.github.com/repos/octocat/CheatSheet/releases/assets/201",
              "browser_download_url": "https://github.com/octocat/CheatSheet/releases/download/v1.2.0/CheatSheet.exe",
              "size": 52428800
            },
            {
              "name": "CheatSheet.exe.sha256",
              "url": "https://api.github.com/repos/octocat/CheatSheet/releases/assets/202",
              "browser_download_url": "https://github.com/octocat/CheatSheet/releases/download/v1.2.0/CheatSheet.exe.sha256",
              "size": 84
            }
          ]
        }
        """;

        HttpRequestMessage? capturedRequest = null;
        StubHttpMessageHandler handler = new((request, _) =>
        {
            capturedRequest = request;
            return Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, releaseJson));
        });

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository,
            EncryptedGitHubToken = string.Empty
        });

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal("https://github.com/octocat/CheatSheet/releases/download/v1.2.0/CheatSheet.exe", result.AssetDownloadUrl);
        Assert.Equal("https://github.com/octocat/CheatSheet/releases/download/v1.2.0/CheatSheet.exe.sha256", result.ChecksumDownloadUrl);
        Assert.NotNull(capturedRequest);
        Assert.Null(capturedRequest!.Headers.Authorization);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_AuthenticatedNotFound_ReturnsError()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.NotFound, """{"message":"Not Found"}""")));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository,
            EncryptedGitHubToken = "enc:valid_token"
        });

        Assert.Equal(UpdateCheckStatus.Error, result.Status);
        Assert.Contains("No published releases", result.ErrorMessage);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ForbiddenWithRateLimitHeader_ReturnsRateLimited()
    {
        StubHttpMessageHandler handler = new((_, _) =>
        {
            HttpResponseMessage response = CreateJsonResponse(HttpStatusCode.Forbidden, """{"message":"API rate limit exceeded"}""");
            response.Headers.Add("X-RateLimit-Remaining", "0");
            return Task.FromResult(response);
        });

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository
        });

        Assert.Equal(UpdateCheckStatus.RateLimited, result.Status);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_TooManyRequests_ReturnsRateLimited()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.TooManyRequests, """{"message":"Rate limit exceeded"}""")));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository
        });

        Assert.Equal(UpdateCheckStatus.RateLimited, result.Status);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ForbiddenWithoutRateLimit_ReturnsAuthenticationRequired()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.Forbidden, """{"message":"Resource not accessible by personal access token"}""")));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository,
            EncryptedGitHubToken = "enc:insufficient_scope_token"
        });

        Assert.Equal(UpdateCheckStatus.AuthenticationRequired, result.Status);
        Assert.Contains("token has Contents: Read", result.ErrorMessage);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_AnonymousForbiddenWithoutRateLimit_DoesNotBlameExistingToken()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.Forbidden, """{"message":"Forbidden"}""")));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository,
            EncryptedGitHubToken = string.Empty
        });

        Assert.Equal(UpdateCheckStatus.AuthenticationRequired, result.Status);
        Assert.DoesNotContain("Ensure your", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_FallbackExeAndSha256SumsAndBrowserDownloadUrl_ResolvesCorrectly()
    {
        const string releaseJson = """
        {
          "tag_name": "v2.0.0",
          "name": "",
          "body": "Release notes",
          "html_url": "https://github.com/octocat/CheatSheet/releases/tag/v2.0.0",
          "assets": [
            {
              "name": "CheatSheet-win-x64.exe",
              "browser_download_url": "https://github.com/octocat/CheatSheet/releases/download/v2.0.0/CheatSheet-win-x64.exe",
              "size": 123456
            },
            {
              "name": "SHA256SUMS.txt",
              "browser_download_url": "https://github.com/octocat/CheatSheet/releases/download/v2.0.0/SHA256SUMS.txt",
              "size": 90
            }
          ]
        }
        """;

        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, releaseJson)));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository
        });

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal("v2.0.0", result.ReleaseName);
        Assert.Equal("CheatSheet-win-x64.exe", result.AssetName);
        Assert.Equal("https://github.com/octocat/CheatSheet/releases/download/v2.0.0/CheatSheet-win-x64.exe", result.AssetDownloadUrl);
        Assert.Equal("https://github.com/octocat/CheatSheet/releases/download/v2.0.0/SHA256SUMS.txt", result.ChecksumDownloadUrl);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_NetworkFailure_ReturnsNetworkError()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            throw new HttpRequestException("Host unreachable"));

        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult result = await service.CheckForUpdatesAsync(new AppSettings
        {
            UpdateRepository = SampleRepository
        });

        Assert.Equal(UpdateCheckStatus.NetworkError, result.Status);
    }

    [Fact]
    public async Task DownloadUpdateAsync_FollowsCrossHostRedirectStrippingAuth_ReportsProgressAndVerifiesPeAndSha256()
    {
        byte[] fakeExecutableBytes = CreateValidPePayload(16384);
        string expectedSha256 = Convert.ToHexString(SHA256.HashData(fakeExecutableBytes)).ToLowerInvariant();
        string checksumText = $"{expectedSha256}  CheatSheet.exe\n";

        List<CapturedRequest> requests = [];

        StubHttpMessageHandler handler = new((request, _) =>
        {
            requests.Add(new CapturedRequest(
                request.RequestUri!.ToString(),
                request.Headers.Authorization?.ToString(),
                request.Headers.Accept.ToString(),
                request.Headers.UserAgent.ToString()));

            string url = request.RequestUri.ToString();
            if (url == "https://api.github.com/repos/octocat/CheatSheet/releases/assets/101")
            {
                HttpResponseMessage redirect = new(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://objects.githubusercontent.com/github-production-release-asset/101?sig=abc");
                return Task.FromResult(redirect);
            }

            if (url == "https://objects.githubusercontent.com/github-production-release-asset/101?sig=abc")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(fakeExecutableBytes)
                });
            }

            if (url == "https://api.github.com/repos/octocat/CheatSheet/releases/assets/102")
            {
                HttpResponseMessage redirect = new(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://objects.githubusercontent.com/github-production-release-asset/102?sig=def");
                return Task.FromResult(redirect);
            }

            if (url == "https://objects.githubusercontent.com/github-production-release-asset/102?sig=def")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(checksumText, Encoding.UTF8, "text/plain")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using TempDirectoryScope tempDir = new();
        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult update = UpdateCheckResult.Available(
            currentVersion: "1.0.0",
            latestVersion: "1.1.0",
            releaseTag: "v1.1.0",
            releaseName: "v1.1.0",
            releaseNotes: "Notes",
            releasePageUrl: "https://github.com/octocat/CheatSheet/releases/tag/v1.1.0",
            assetName: "CheatSheet.exe",
            assetDownloadUrl: "https://api.github.com/repos/octocat/CheatSheet/releases/assets/101",
            assetSizeBytes: fakeExecutableBytes.Length,
            checksumDownloadUrl: "https://api.github.com/repos/octocat/CheatSheet/releases/assets/102");

        AppSettings settings = new()
        {
            UpdateRepository = SampleRepository,
            EncryptedGitHubToken = "enc:test-token-beta"
        };

        List<UpdateDownloadProgress> progressEvents = [];
        DirectProgress<UpdateDownloadProgress> progress = new(progressEvents.Add);

        string savedPath = await service.DownloadUpdateAsync(update, settings, tempDir.Path, progress);

        Assert.Equal(Path.Combine(tempDir.Path, "CheatSheet.exe"), savedPath);
        Assert.True(File.Exists(savedPath));
        Assert.Equal(fakeExecutableBytes, await File.ReadAllBytesAsync(savedPath));

        Assert.Equal(4, requests.Count);

        // Initial asset request has Bearer auth + octet-stream accept
        Assert.Equal("Bearer test-token-beta", requests[0].Authorization);
        Assert.Contains("application/octet-stream", requests[0].Accept);
        Assert.Contains("CheatSheet/1.0.0", requests[0].UserAgent);

        // Redirected blob request MUST strip Authorization while keeping User-Agent
        Assert.Null(requests[1].Authorization);
        Assert.Contains("CheatSheet/1.0.0", requests[1].UserAgent);

        // Checksum asset request also sends auth to GitHub API and strips on cross-host redirect
        Assert.Equal("Bearer test-token-beta", requests[2].Authorization);
        Assert.Null(requests[3].Authorization);

        Assert.NotEmpty(progressEvents);
        Assert.Equal(fakeExecutableBytes.Length, progressEvents[^1].BytesReceived);
        Assert.Equal(100.0, progressEvents[^1].Percentage);
    }

    [Fact]
    public async Task DownloadUpdateAsync_Sha256Mismatch_ThrowsAndDeletesTempFile()
    {
        byte[] fakeExecutableBytes = CreateValidPePayload(4096);
        string wrongChecksumText = "0000000000000000000000000000000000000000000000000000000000000000  CheatSheet.exe\n";

        StubHttpMessageHandler handler = new((request, _) =>
        {
            string url = request.RequestUri!.ToString();
            if (url.EndsWith("/101", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(fakeExecutableBytes)
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(wrongChecksumText, Encoding.UTF8, "text/plain")
            });
        });

        using TempDirectoryScope tempDir = new();
        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult update = UpdateCheckResult.Available(
            currentVersion: "1.0.0",
            latestVersion: "1.1.0",
            releaseTag: "v1.1.0",
            releaseName: "v1.1.0",
            releaseNotes: string.Empty,
            releasePageUrl: string.Empty,
            assetName: "CheatSheet.exe",
            assetDownloadUrl: "https://api.github.com/repos/octocat/CheatSheet/releases/assets/101",
            assetSizeBytes: fakeExecutableBytes.Length,
            checksumDownloadUrl: "https://api.github.com/repos/octocat/CheatSheet/releases/assets/102");

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DownloadUpdateAsync(update, new AppSettings(), tempDir.Path));

        Assert.Contains("SHA-256 checksum mismatch", ex.Message);
        Assert.Empty(Directory.GetFiles(tempDir.Path));
    }

    [Fact]
    public async Task DownloadUpdateAsync_InvalidPeHeader_ThrowsAndDeletesTempFile()
    {
        byte[] htmlPayload = Encoding.UTF8.GetBytes("<html><body>Not an executable</body></html>");

        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(htmlPayload)
            }));

        using TempDirectoryScope tempDir = new();
        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult update = UpdateCheckResult.Available(
            currentVersion: "1.0.0",
            latestVersion: "1.1.0",
            releaseTag: "v1.1.0",
            releaseName: "v1.1.0",
            releaseNotes: string.Empty,
            releasePageUrl: string.Empty,
            assetName: "CheatSheet.exe",
            assetDownloadUrl: "https://api.github.com/repos/octocat/CheatSheet/releases/assets/101",
            assetSizeBytes: htmlPayload.Length);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DownloadUpdateAsync(update, new AppSettings(), tempDir.Path));

        Assert.Contains("not a valid Windows executable", ex.Message);
        Assert.Empty(Directory.GetFiles(tempDir.Path));
    }

    [Fact]
    public async Task DownloadUpdateAsync_HttpAssetUrl_ThrowsInvalidOperationException()
    {
        using TempDirectoryScope tempDir = new();
        using HttpClient httpClient = new(new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("Network call should not happen for HTTP URL.")));
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult update = UpdateCheckResult.Available(
            currentVersion: "1.0.0",
            latestVersion: "1.1.0",
            releaseTag: "v1.1.0",
            releaseName: "v1.1.0",
            releaseNotes: string.Empty,
            releasePageUrl: string.Empty,
            assetName: "CheatSheet.exe",
            assetDownloadUrl: "http://example.com/CheatSheet.exe",
            assetSizeBytes: 1024);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DownloadUpdateAsync(update, new AppSettings(), tempDir.Path));

        Assert.Contains("HTTPS", ex.Message);
    }

    [Fact]
    public async Task DownloadUpdateAsync_RedirectToHttp_ThrowsInvalidOperationException()
    {
        StubHttpMessageHandler handler = new((_, _) =>
        {
            HttpResponseMessage redirect = new(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("http://objects.githubusercontent.com/CheatSheet.exe");
            return Task.FromResult(redirect);
        });

        using TempDirectoryScope tempDir = new();
        using HttpClient httpClient = new(handler);
        using GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), httpClient);

        UpdateCheckResult update = UpdateCheckResult.Available(
            currentVersion: "1.0.0",
            latestVersion: "1.1.0",
            releaseTag: "v1.1.0",
            releaseName: "v1.1.0",
            releaseNotes: string.Empty,
            releasePageUrl: string.Empty,
            assetName: "CheatSheet.exe",
            assetDownloadUrl: "https://github.com/octocat/CheatSheet/releases/download/v1.1.0/CheatSheet.exe",
            assetSizeBytes: 1024);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DownloadUpdateAsync(update, new AppSettings(), tempDir.Path));

        Assert.Contains("HTTPS", ex.Message);
        Assert.Empty(Directory.GetFiles(tempDir.Path));
    }

    [Fact]
    public async Task Dispose_WithInjectedHttpClient_DoesNotDisposeInjectedClient()
    {
        StubHttpMessageHandler handler = new((_, _) =>
            Task.FromResult(CreateJsonResponse(HttpStatusCode.OK, "{}")));

        using HttpClient injectedClient = new(handler);
        GitHubUpdateService service = new("1.0.0", new PassThroughSecretProtector(), injectedClient);
        service.Dispose();

        using HttpResponseMessage response = await injectedClient.GetAsync("https://example.com");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static byte[] CreateValidPePayload(int length)
    {
        byte[] bytes = new byte[length];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        for (int i = 2; i < length; i++)
        {
            bytes[i] = (byte)(i % 251);
        }

        return bytes;
    }

    private static HttpResponseMessage CreateJsonResponse(HttpStatusCode statusCode, string json) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed record CapturedRequest(
        string Url,
        string? Authorization,
        string Accept,
        string UserAgent);

    private sealed class PassThroughSecretProtector : ISecretProtector
    {
        private const string Prefix = "enc:";

        public string Protect(string plainText) => $"{Prefix}{plainText}";

        public string Unprotect(string protectedData) =>
            protectedData.StartsWith(Prefix, StringComparison.Ordinal)
                ? protectedData[Prefix.Length..]
                : protectedData;
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class DirectProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    private sealed class TempDirectoryScope : IDisposable
    {
        public TempDirectoryScope()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"CheatSheetUpdaterTests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup of temp test directory.
            }
        }
    }
}
