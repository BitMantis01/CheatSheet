using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class StartupArgumentParserTests
{
    [Fact]
    public void ShouldStartMinimized_ReturnsFalse_ForNullOrEmptyArgs()
    {
        Assert.False(StartupArgumentParser.ShouldStartMinimized(null));
        Assert.False(StartupArgumentParser.ShouldStartMinimized([]));
    }

    [Theory]
    [InlineData("--minimized")]
    [InlineData("--MINIMIZED")]
    [InlineData("--Minimized")]
    [InlineData("  --minimized  ")]
    public void ShouldStartMinimized_ReturnsTrue_WhenMinimizedFlagIsPresentRegardlessOfCase(string flag)
    {
        Assert.True(StartupArgumentParser.ShouldStartMinimized(["--other", flag]));
    }

    [Fact]
    public void ShouldStartMinimized_ReturnsFalse_WhenMinimizedFlagIsAbsent()
    {
        Assert.False(StartupArgumentParser.ShouldStartMinimized(["--tray", "-m", "minimized"]));
    }

    [Fact]
    public void FormatAutoStartCommand_WrapsExecutablePathInQuotesAndAppendsMinimizedFlag()
    {
        string exePath = @"C:\Program Files\CheatSheet\CheatSheet.App.exe";

        string command = StartupArgumentParser.FormatAutoStartCommand(exePath);

        Assert.Equal("\"C:\\Program Files\\CheatSheet\\CheatSheet.App.exe\" --minimized", command);
    }

    [Fact]
    public void FormatAutoStartCommand_NormalizesExistingQuotesAndWhitespace()
    {
        string command = StartupArgumentParser.FormatAutoStartCommand("  \"C:\\CheatSheet\\CheatSheet.App.exe\"  ");

        Assert.Equal("\"C:\\CheatSheet\\CheatSheet.App.exe\" --minimized", command);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    public void FormatAutoStartCommand_ThrowsArgumentException_WhenPathIsEmpty(string invalidPath)
    {
        Assert.Throws<ArgumentException>(() => StartupArgumentParser.FormatAutoStartCommand(invalidPath));
    }
}
