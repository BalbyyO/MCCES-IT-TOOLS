namespace Workbench.Core.Security;

/// <summary>
/// Encryption/decryption mechanism for secret blobs on disk.
/// </summary>
public enum SecretProtectionMode
{
    /// <summary>
    /// Automatically detects DPAPI-NG (ASN.1 CMS envelope) vs classic Windows DPAPI.
    /// </summary>
    Auto = 0,
    Dpapi = 1,
    DpapiNg = 2
}
