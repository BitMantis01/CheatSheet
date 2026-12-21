namespace CheatSheet.Core.Interfaces;

public interface ISecretProtector
{
    string Protect(string plainText);
    string Unprotect(string protectedData);
}
