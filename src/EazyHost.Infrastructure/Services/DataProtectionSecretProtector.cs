using EazyHost.Core.Interfaces;
using Microsoft.AspNetCore.DataProtection;

namespace EazyHost.Infrastructure.Services;

public sealed class DataProtectionSecretProtector : ISecretProtector
{
    private const string Purpose = "EazyHost.DockerApp.Secrets.v1";
    private readonly IDataProtector _protector;

    public DataProtectionSecretProtector(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector(Purpose);
    }

    public string Protect(string plaintext) =>
        string.IsNullOrEmpty(plaintext) ? string.Empty : _protector.Protect(plaintext);

    public string Unprotect(string ciphertext)
    {
        if (string.IsNullOrEmpty(ciphertext)) return string.Empty;
        try
        {
            return _protector.Unprotect(ciphertext);
        }
        catch
        {
            return string.Empty;
        }
    }
}

