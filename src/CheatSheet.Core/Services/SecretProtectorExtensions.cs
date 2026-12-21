using CheatSheet.Core.Interfaces;

namespace CheatSheet.Core.Services;

internal static class SecretProtectorExtensions
{
    public static string UnprotectOrEmpty(this ISecretProtector secretProtector, string? protectedData)
    {
        if (string.IsNullOrWhiteSpace(protectedData))
        {
            return string.Empty;
        }

        try
        {
            return secretProtector.Unprotect(protectedData) ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}
