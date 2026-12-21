using System.Security.Cryptography;
using System.Text;
using CheatSheet.Core.Interfaces;

namespace CheatSheet.App.Platform;

public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] AppEntropy = Encoding.UTF8.GetBytes("CheatSheet.GeminiApiKey.DPAPI.v1");

    public DpapiSecretProtector()
    {
    }

    public string Protect(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        byte[] protectedBytes = ProtectedData.Protect(plainBytes, AppEntropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
    }

    public string Unprotect(string protectedData)
    {
        if (string.IsNullOrWhiteSpace(protectedData))
        {
            return string.Empty;
        }

        try
        {
            byte[] protectedBytes = Convert.FromBase64String(protectedData);
            byte[] plainBytes = ProtectedData.Unprotect(protectedBytes, AppEntropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (FormatException)
        {
            return string.Empty;
        }
        catch (CryptographicException)
        {
            return string.Empty;
        }
    }
}
