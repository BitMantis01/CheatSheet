namespace CheatSheet.Core.Services;

public static class StartupArgumentParser
{
    public const string MinimizedArgument = "--minimized";

    public static bool ShouldStartMinimized(string[]? args)
    {
        if (args is null || args.Length == 0)
        {
            return false;
        }

        foreach (string? arg in args)
        {
            if (string.Equals(arg?.Trim(), MinimizedArgument, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string FormatAutoStartCommand(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Executable path cannot be null or whitespace.", nameof(executablePath));
        }

        string normalizedPath = executablePath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(normalizedPath))
        {
            throw new ArgumentException("Executable path cannot be empty.", nameof(executablePath));
        }

        return $"\"{normalizedPath}\" {MinimizedArgument}";
    }
}
