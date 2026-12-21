namespace CheatSheet.Core.Services;

public static class UpdateScriptGenerator
{
    private const int Sha256HexLength = 64;
    private const int MaxWaitAttempts = 30;
    private const int MaxSwapAttempts = 15;
    private const byte PeMagicFirstByte = (byte)'M';
    private const byte PeMagicSecondByte = (byte)'Z';

    public static string? ParseExpectedSha256(string checksumFileContent, string assetFileName)
    {
        if (string.IsNullOrWhiteSpace(checksumFileContent))
        {
            return null;
        }

        string normalizedAssetName = ExtractFileName(assetFileName);
        string? bareHashCandidate = null;
        int namedEntryCount = 0;

        string[] lines = checksumFileContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
            {
                continue;
            }

            if (!TryParseChecksumLine(line, out string hash, out string? entryFileName))
            {
                continue;
            }

            if (string.IsNullOrEmpty(entryFileName))
            {
                bareHashCandidate ??= hash;
                continue;
            }

            namedEntryCount++;
            if (!string.IsNullOrEmpty(normalizedAssetName) &&
                string.Equals(ExtractFileName(entryFileName), normalizedAssetName, StringComparison.OrdinalIgnoreCase))
            {
                return hash;
            }
        }

        return namedEntryCount == 0 ? bareHashCandidate : null;
    }

    public static bool IsValidPeExecutable(ReadOnlySpan<byte> headerBytes) =>
        headerBytes.Length >= 2 &&
        headerBytes[0] == PeMagicFirstByte &&
        headerBytes[1] == PeMagicSecondByte;

    public static string BuildWindowsUpdateScript(
        int processId,
        string downloadedExePath,
        string targetExePath,
        string backupExePath)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(processId);
        ValidateScriptPath(downloadedExePath, nameof(downloadedExePath));
        ValidateScriptPath(targetExePath, nameof(targetExePath));
        ValidateScriptPath(backupExePath, nameof(backupExePath));

        string safeDownloadedPath = EscapeBatchLiteral(downloadedExePath.Trim());
        string safeTargetPath = EscapeBatchLiteral(targetExePath.Trim());
        string safeBackupPath = EscapeBatchLiteral(backupExePath.Trim());

        string[] lines =
        [
            "@echo off",
            "setlocal EnableExtensions",
            string.Empty,
            $"set \"PID={processId}\"",
            $"set \"DOWNLOADED={safeDownloadedPath}\"",
            $"set \"TARGET={safeTargetPath}\"",
            $"set \"BACKUP={safeBackupPath}\"",
            "set /a WAIT_ATTEMPTS=0",
            $"set /a MAX_WAIT_ATTEMPTS={MaxWaitAttempts}",
            string.Empty,
            ":wait_for_exit",
            "tasklist /FI \"PID eq %PID%\" /FO CSV /NH 2>NUL | findstr /C:\"\\\"%PID%\\\"\" >NUL",
            "if errorlevel 1 goto backup_current",
            "set /a WAIT_ATTEMPTS+=1",
            "if %WAIT_ATTEMPTS% GEQ %MAX_WAIT_ATTEMPTS% goto cleanup_and_exit",
            "ping 127.0.0.1 -n 2 >NUL",
            "goto wait_for_exit",
            string.Empty,
            ":backup_current",
            "if exist \"%TARGET%\" (",
            "    copy /Y \"%TARGET%\" \"%BACKUP%\" >NUL 2>&1",
            "    if errorlevel 1 goto cleanup_and_exit",
            ")",
            string.Empty,
            "set /a SWAP_ATTEMPTS=0",
            $"set /a MAX_SWAP_ATTEMPTS={MaxSwapAttempts}",
            string.Empty,
            ":swap_executable",
            "move /Y \"%DOWNLOADED%\" \"%TARGET%\" >NUL 2>&1",
            "if not errorlevel 1 goto launch_updated",
            "copy /Y \"%DOWNLOADED%\" \"%TARGET%\" >NUL 2>&1",
            "if not errorlevel 1 (",
            "    del /F /Q \"%DOWNLOADED%\" >NUL 2>&1",
            "    goto launch_updated",
            ")",
            "set /a SWAP_ATTEMPTS+=1",
            "if %SWAP_ATTEMPTS% GEQ %MAX_SWAP_ATTEMPTS% goto rollback",
            "ping 127.0.0.1 -n 2 >NUL",
            "goto swap_executable",
            string.Empty,
            ":rollback",
            "if exist \"%BACKUP%\" (",
            "    copy /Y \"%BACKUP%\" \"%TARGET%\" >NUL 2>&1",
            "    del /F /Q \"%BACKUP%\" >NUL 2>&1",
            ")",
            "goto cleanup_and_exit",
            string.Empty,
            ":launch_updated",
            "if exist \"%BACKUP%\" del /F /Q \"%BACKUP%\" >NUL 2>&1",
            "start \"\" \"%TARGET%\"",
            string.Empty,
            ":cleanup_and_exit",
            "(goto) 2>nul & del /F /Q \"%~f0\" >NUL 2>&1"
        ];

        return string.Join("\r\n", lines) + "\r\n";
    }

    private static bool TryParseChecksumLine(string line, out string normalizedHash, out string? entryFileName)
    {
        normalizedHash = string.Empty;
        entryFileName = null;

        int firstWhitespace = FindFirstWhitespaceIndex(line);
        string hashToken = firstWhitespace < 0 ? line : line[..firstWhitespace];

        if (!IsValidSha256Hex(hashToken))
        {
            return false;
        }

        normalizedHash = hashToken.ToLowerInvariant();
        if (firstWhitespace < 0)
        {
            return true;
        }

        string remainder = line[firstWhitespace..].Trim();
        if (remainder.StartsWith('*'))
        {
            remainder = remainder[1..].Trim();
        }

        if (remainder.Length >= 2 && remainder[0] == '"' && remainder[^1] == '"')
        {
            remainder = remainder[1..^1].Trim();
        }

        entryFileName = string.IsNullOrWhiteSpace(remainder) ? null : remainder;
        return true;
    }

    private static int FindFirstWhitespaceIndex(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (char.IsWhiteSpace(value[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsValidSha256Hex(string token)
    {
        if (token.Length != Sha256HexLength)
        {
            return false;
        }

        foreach (char c in token)
        {
            if (!Uri.IsHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static string ExtractFileName(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName))
        {
            return string.Empty;
        }

        string trimmed = pathOrName.Trim();
        int lastSeparator = trimmed.LastIndexOfAny(['/', '\\']);
        return lastSeparator >= 0 ? trimmed[(lastSeparator + 1)..] : trimmed;
    }

    private static void ValidateScriptPath(string path, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, parameterName);

        if (path.IndexOfAny(['\r', '\n', '"']) >= 0)
        {
            throw new ArgumentException("Script path must not contain line breaks or double quotes.", parameterName);
        }
    }

    private static string EscapeBatchLiteral(string value) =>
        value.Replace("%", "%%", StringComparison.Ordinal);
}
