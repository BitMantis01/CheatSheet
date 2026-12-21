using CheatSheet.Core.Services;
using Xunit;

namespace CheatSheet.Tests;

public sealed class UpdateScriptGeneratorTests
{
    private const string SampleHashLower = "a3f5c8d9e0b14726384950a1b2c3d4e5f60718293a4b5c6d7e8f901234567890";
    private const string SampleHashUpper = "A3F5C8D9E0B14726384950A1B2C3D4E5F60718293A4B5C6D7E8F901234567890";
    private const string OtherHashLower = "1111111111111111111111111111111111111111111111111111111111111111";

    [Theory]
    [InlineData($"{SampleHashLower}  CheatSheet.exe", "CheatSheet.exe", SampleHashLower)]
    [InlineData($"{SampleHashLower} *CheatSheet.exe", "CheatSheet.exe", SampleHashLower)]
    [InlineData($"{SampleHashUpper}  ./release/CheatSheet.exe", "cheatsheet.exe", SampleHashLower)]
    [InlineData($"{SampleHashUpper}\r\n", "CheatSheet.exe", SampleHashLower)]
    public void ParseExpectedSha256_ValidFormats_ReturnsNormalizedLowercaseHash(
        string checksumContent,
        string assetFileName,
        string expectedHash)
    {
        string? parsed = UpdateScriptGenerator.ParseExpectedSha256(checksumContent, assetFileName);

        Assert.Equal(expectedHash, parsed);
    }

    [Fact]
    public void ParseExpectedSha256_MultiEntryFile_SelectsMatchingAsset()
    {
        string content = $"""
            # Release checksums
            {OtherHashLower}  OtherTool.exe
            {SampleHashUpper} *CheatSheet.exe
            """;

        string? parsed = UpdateScriptGenerator.ParseExpectedSha256(content, "CheatSheet.exe");

        Assert.Equal(SampleHashLower, parsed);
    }

    [Fact]
    public void ParseExpectedSha256_MultiEntryFileWithoutMatchingAsset_ReturnsNull()
    {
        string content = $"{OtherHashLower}  OtherTool.exe\n";

        string? parsed = UpdateScriptGenerator.ParseExpectedSha256(content, "CheatSheet.exe");

        Assert.Null(parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-hash  CheatSheet.exe")]
    [InlineData("abcdef1234  CheatSheet.exe")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz  CheatSheet.exe")]
    public void ParseExpectedSha256_InvalidContent_ReturnsNull(string checksumContent)
    {
        string? parsed = UpdateScriptGenerator.ParseExpectedSha256(checksumContent, "CheatSheet.exe");

        Assert.Null(parsed);
    }

    [Fact]
    public void IsValidPeExecutable_MzHeader_ReturnsTrue()
    {
        byte[] validPe = [0x4D, 0x5A, 0x90, 0x00];

        Assert.True(UpdateScriptGenerator.IsValidPeExecutable(validPe));
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0x4D })]
    [InlineData(new byte[] { 0x3C, 0x21, 0x44, 0x4F })]
    [InlineData(new byte[] { 0x7F, 0x45, 0x4C, 0x46 })]
    public void IsValidPeExecutable_NonPeBytes_ReturnsFalse(byte[] bytes)
    {
        Assert.False(UpdateScriptGenerator.IsValidPeExecutable(bytes));
    }

    [Fact]
    public void BuildWindowsUpdateScript_GeneratesWaitBackupSwapRollbackRelaunchAndCleanup()
    {
        const string downloadedPath = @"C:\Users\Test\AppData\Local\Temp\CheatSheet.exe";
        const string targetPath = @"C:\Apps\CheatSheet\CheatSheet.exe";
        const string backupPath = @"C:\Apps\CheatSheet\CheatSheet.exe.bak";

        string script = UpdateScriptGenerator.BuildWindowsUpdateScript(
            processId: 4242,
            downloadedExePath: downloadedPath,
            targetExePath: targetPath,
            backupExePath: backupPath);

        Assert.Contains("set \"PID=4242\"", script);
        Assert.Contains($"set \"DOWNLOADED={downloadedPath}\"", script);
        Assert.Contains($"set \"TARGET={targetPath}\"", script);
        Assert.Contains($"set \"BACKUP={backupPath}\"", script);
        Assert.Contains("tasklist /FI \"PID eq %PID%\"", script);
        Assert.Contains("copy /Y \"%TARGET%\" \"%BACKUP%\"", script);
        Assert.Contains("move /Y \"%DOWNLOADED%\" \"%TARGET%\"", script);
        Assert.Contains(":rollback", script);
        Assert.Contains("copy /Y \"%BACKUP%\" \"%TARGET%\"", script);
        Assert.Contains("start \"\" \"%TARGET%\"", script);
        Assert.Contains("del /F /Q \"%~f0\"", script);
        Assert.Contains("\r\n", script);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void BuildWindowsUpdateScript_NonPositiveProcessId_ThrowsArgumentOutOfRangeException(int processId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            UpdateScriptGenerator.BuildWindowsUpdateScript(
                processId,
                @"C:\temp\new.exe",
                @"C:\app\CheatSheet.exe",
                @"C:\app\CheatSheet.exe.bak"));
    }

    [Fact]
    public void BuildWindowsUpdateScript_PathWithQuoteOrNewline_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            UpdateScriptGenerator.BuildWindowsUpdateScript(
                1234,
                "C:\\temp\\new\"exe",
                @"C:\app\CheatSheet.exe",
                @"C:\app\CheatSheet.exe.bak"));

        Assert.Throws<ArgumentException>(() =>
            UpdateScriptGenerator.BuildWindowsUpdateScript(
                1234,
                @"C:\temp\new.exe",
                "C:\\app\\CheatSheet.exe\r\ncalc.exe",
                @"C:\app\CheatSheet.exe.bak"));
    }
}
