namespace CheatSheet.Core.Models;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    NotConfigured,
    AuthenticationRequired,
    RateLimited,
    NetworkError,
    Error
}
