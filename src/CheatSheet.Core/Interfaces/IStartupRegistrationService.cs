namespace CheatSheet.Core.Interfaces;

public interface IStartupRegistrationService
{
    bool IsAutoStartEnabled();
    void EnableAutoStart();
    void DisableAutoStart();
}
