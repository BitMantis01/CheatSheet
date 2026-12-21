using System.Diagnostics;
using System.IO;
using System.Text;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Services;

namespace CheatSheet.App.Platform;

public sealed class WindowsUpdateInstaller : IUpdateInstaller
{
    private const string LogCategory = "Updater";
    private const string UpdateScriptFileName = "apply-update.cmd";
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Action _initiateShutdown;
    private readonly IAppLogger? _logger;

    public WindowsUpdateInstaller(Action initiateShutdown, IAppLogger? logger = null)
    {
        _initiateShutdown = initiateShutdown ?? throw new ArgumentNullException(nameof(initiateShutdown));
        _logger = logger;
    }

    public static string GetDefaultUpdatesDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "CheatSheet", "Updates");
    }

    public void LaunchSwapAndRestart(
        string downloadedExecutablePath,
        string targetExecutablePath,
        int currentProcessId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(downloadedExecutablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetExecutablePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(currentProcessId);

        string updatesDirectory = GetDefaultUpdatesDirectory();
        Directory.CreateDirectory(updatesDirectory);

        string backupPath = $"{targetExecutablePath}.bak";
        string scriptPath = Path.Combine(updatesDirectory, UpdateScriptFileName);

        string scriptContent = UpdateScriptGenerator.BuildWindowsUpdateScript(
            currentProcessId,
            downloadedExecutablePath,
            targetExecutablePath,
            backupPath);

        File.WriteAllText(scriptPath, scriptContent, Utf8WithoutBom);

        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{scriptPath}\"\"",
            WorkingDirectory = updatesDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        using Process? process = Process.Start(startInfo);
        if (process is null)
        {
            throw new InvalidOperationException("Could not start the Windows update swap script.");
        }

        _logger?.LogInfo(
            LogCategory,
            $"Launched update swap script for PID {currentProcessId} targeting '{targetExecutablePath}'.");

        _initiateShutdown();
    }
}
