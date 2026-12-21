namespace CheatSheet.Core.Interfaces;

public interface IUpdateInstaller
{
    void LaunchSwapAndRestart(
        string downloadedExecutablePath,
        string targetExecutablePath,
        int currentProcessId);
}
