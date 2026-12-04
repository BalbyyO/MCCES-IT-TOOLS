namespace Workbench.PluginHost;

/// <summary>
/// Injectable contract for verifying PowerShell plugin file (<c>.psm1</c>/<c>.psd1</c>) Authenticode signatures.
/// </summary>
public interface ISignatureVerifier
{
    SignatureVerificationResult VerifyFile(
        string filePath,
        IReadOnlyCollection<string> allowedThumbprints,
        bool requireTimestamp = false);
}
