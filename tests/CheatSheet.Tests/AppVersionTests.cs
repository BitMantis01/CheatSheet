using CheatSheet.Core.Models;
using Xunit;

namespace CheatSheet.Tests;

public sealed class AppVersionTests
{
    [Theory]
    [InlineData("v1.2.3", 1, 2, 3, "")]
    [InlineData("V1.2.3", 1, 2, 3, "")]
    [InlineData("1.2.3", 1, 2, 3, "")]
    [InlineData("1.2.3.0", 1, 2, 3, "")]
    [InlineData("1.2", 1, 2, 0, "")]
    [InlineData("v1.2.3-beta.1", 1, 2, 3, "beta.1")]
    [InlineData("1.2.3+commitsha", 1, 2, 3, "")]
    [InlineData("v1.2.3-rc.2+build-sha-42", 1, 2, 3, "rc.2")]
    [InlineData("  v2.0.10-alpha.1+abc123  ", 2, 0, 10, "alpha.1")]
    public void TryParse_ValidVersionStrings_ParsesComponents(
        string raw,
        int expectedMajor,
        int expectedMinor,
        int expectedPatch,
        string expectedPreRelease)
    {
        bool parsed = AppVersion.TryParse(raw, out AppVersion version);

        Assert.True(parsed);
        Assert.Equal(expectedMajor, version.Major);
        Assert.Equal(expectedMinor, version.Minor);
        Assert.Equal(expectedPatch, version.Patch);
        Assert.Equal(expectedPreRelease, version.PreRelease);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("v")]
    [InlineData("not-a-version")]
    [InlineData("1")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-beta..1")]
    [InlineData("-1.2.3")]
    [InlineData("1.-2.3")]
    [InlineData("1.2.x")]
    public void TryParse_InvalidVersionStrings_ReturnsFalse(string? raw)
    {
        bool parsed = AppVersion.TryParse(raw, out AppVersion version);

        Assert.False(parsed);
        Assert.Equal(default, version);
    }

    [Theory]
    [InlineData(1, 2, 3, "", "v1.2.3")]
    [InlineData(1, 2, 3, "beta.1", "v1.2.3-beta.1")]
    [InlineData(0, 1, 0, "rc.1", "v0.1.0-rc.1")]
    public void ToTagString_FormatsExpectedGitTag(
        int major,
        int minor,
        int patch,
        string preRelease,
        string expectedTag)
    {
        AppVersion version = new(major, minor, patch, preRelease);

        Assert.Equal(expectedTag, version.ToTagString());
    }

    [Theory]
    [InlineData("1.0.0-rc.1", "1.0.0")]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1")]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha.beta")]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.10")]
    [InlineData("1.0.0-1", "1.0.0-alpha")]
    [InlineData("1.0.0", "1.0.1")]
    [InlineData("1.0.9", "1.1.0")]
    [InlineData("1.9.9", "2.0.0-alpha.1")]
    public void CompareTo_FollowsSemanticVersionPrecedence(string lowerRaw, string higherRaw)
    {
        Assert.True(AppVersion.TryParse(lowerRaw, out AppVersion lower));
        Assert.True(AppVersion.TryParse(higherRaw, out AppVersion higher));

        Assert.True(lower.CompareTo(higher) < 0);
        Assert.True(higher.CompareTo(lower) > 0);
        Assert.True(lower < higher);
        Assert.True(higher > lower);
        Assert.True(lower <= higher);
        Assert.True(higher >= lower);
    }

    [Fact]
    public void Equality_NormalizesEmptyPreReleaseAndIgnoresBuildMetadata()
    {
        Assert.True(AppVersion.TryParse("v1.2.3+abc123", out AppVersion withBuildMeta));
        Assert.True(AppVersion.TryParse("1.2.3.0", out AppVersion fourPart));
        AppVersion direct = new(1, 2, 3, "");

        Assert.Equal(direct, withBuildMeta);
        Assert.Equal(direct, fourPart);
        Assert.Equal(0, direct.CompareTo(withBuildMeta));
        Assert.Equal(default, new AppVersion(0, 0, 0, string.Empty));
        Assert.Equal(string.Empty, default(AppVersion).PreRelease);
    }
}
