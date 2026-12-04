using System.Security.Cryptography;

namespace Workbench.Core.Security;

/// <summary>
/// Protects and unprotects local application secrets (such as the CUCM Application User credential)
/// using Windows DPAPI or DPAPI-NG.
/// </summary>
public interface ISecretProtector
{
    byte[] ProtectDpapi(string plaintext, DataProtectionScope scope = DataProtectionScope.LocalMachine, byte[]? optionalEntropy = null);
    string UnprotectDpapi(byte[] protectedBytes, DataProtectionScope scope = DataProtectionScope.LocalMachine, byte[]? optionalEntropy = null);
    byte[] ProtectDpapiNg(string plaintext, string protectionDescriptor = "LOCAL=machine");
    string UnprotectDpapiNg(byte[] protectedBytes);
    void ProtectSecretToFile(string filePath, string plaintext, SecretProtectionMode mode = SecretProtectionMode.Dpapi, DataProtectionScope scope = DataProtectionScope.LocalMachine, string protectionDescriptor = "LOCAL=machine", byte[]? optionalEntropy = null);
    string UnprotectSecretFile(string filePath, SecretProtectionMode mode = SecretProtectionMode.Auto, DataProtectionScope scope = DataProtectionScope.LocalMachine, byte[]? optionalEntropy = null);
}
