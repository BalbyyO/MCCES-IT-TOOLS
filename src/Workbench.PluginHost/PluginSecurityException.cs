namespace Workbench.PluginHost;

/// <summary>
/// Thrown when a PowerShell plugin fails Authenticode signature or allowlist verification.
/// </summary>
public sealed class PluginSecurityException : UnauthorizedAccessException
{
    public PluginSecurityException(string filePath, SignatureVerificationResult verificationResult)
        : base($"Plugin signature verification failed for '{filePath}': {verificationResult.Reason}")
    {
        FilePath = filePath;
        VerificationResult = verificationResult;
    }

    public string FilePath { get; }
    public SignatureVerificationResult VerificationResult { get; }
}
