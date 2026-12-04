namespace Workbench.PluginHost;

/// <summary>
/// Outcome of verifying a PowerShell plugin file's Authenticode signature and signer thumbprint allowlist.
/// </summary>
public sealed record SignatureVerificationResult(
    bool IsValid,
    string FilePath,
    string Status,
    string? SignerThumbprint,
    string? SignerSubject,
    string Reason);
