using System.IO;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Services;
using Microsoft.Win32;

namespace CheatSheet.App.Platform;

public sealed class WindowsRegistryStartupService : IStartupRegistrationService
{
    internal const string RunRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ApplicationValueName = "CheatSheet";
    private const string ExecutableFileName = "CheatSheet.App.exe";

    public bool IsAutoStartEnabled()
    {
        using RegistryKey? runKey = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: false);
        if (runKey is null)
        {
            return false;
        }

        return runKey.GetValue(ApplicationValueName) is string registeredCommand
            && !string.IsNullOrWhiteSpace(registeredCommand);
    }

    public void EnableAutoStart()
    {
        using RegistryKey runKey = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunRegistryKeyPath, writable: true);

        string executablePath = ResolveExecutablePath();
        string command = StartupArgumentParser.FormatAutoStartCommand(executablePath);
        runKey.SetValue(ApplicationValueName, command, RegistryValueKind.String);
    }

    public void DisableAutoStart()
    {
        using RegistryKey? runKey = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: true);
        runKey?.DeleteValue(ApplicationValueName, throwOnMissingValue: false);
    }

    internal static string ResolveExecutablePath()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath)
            && !string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase)
            && processPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        return Path.Combine(AppContext.BaseDirectory, ExecutableFileName);
    }
}
