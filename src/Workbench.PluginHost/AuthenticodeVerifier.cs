using System.Management.Automation;
using System.Management.Automation.Runspaces;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Logging;

namespace Workbench.PluginHost;

/// <summary>
/// Verifies <c>.psm1</c> and <c>.psd1</c> Authenticode signatures via PowerShell <c>Get-AuthenticodeSignature</c>
/// against <see cref="EnvironmentSecurityConfig.AllowedCodeSigningThumbprints"/> and emits CRITICAL Event ID 1010 on failure.
/// </summary>
public sealed class AuthenticodeVerifier : ISignatureVerifier
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".psm1",
        ".psd1"
    };

    private readonly IAuditLogger? _auditLogger;

    public AuthenticodeVerifier(IAuditLogger? auditLogger = null)
    {
        _auditLogger = auditLogger;
    }

    public SignatureVerificationResult VerifyFile(
        string filePath,
        IReadOnlyCollection<string> allowedThumbprints,
        bool requireTimestamp = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(allowedThumbprints);

        var fullPath = Path.GetFullPath(filePath);
        var extension = Path.GetExtension(fullPath);
        if (!AllowedExtensions.Contains(extension))
        {
            return new SignatureVerificationResult(
                false,
                fullPath,
                "UnsupportedFileType",
                null,
                null,
                $"Only .psm1 and .psd1 plugin files may be verified (got '{extension}').");
        }

        if (!File.Exists(fullPath))
        {
            return new SignatureVerificationResult(
                false,
                fullPath,
                "FileNotFound",
                null,
                null,
                $"Plugin file '{fullPath}' does not exist.");
        }

        var fileAttributes = File.GetAttributes(fullPath);
        var moduleDir = Path.GetDirectoryName(fullPath);
        var parentIsReparsePoint = !string.IsNullOrEmpty(moduleDir) &&
                                   Directory.Exists(moduleDir) &&
                                   (File.GetAttributes(moduleDir) & FileAttributes.ReparsePoint) != 0;
        if ((fileAttributes & FileAttributes.ReparsePoint) != 0 || parentIsReparsePoint)
        {
            return new SignatureVerificationResult(
                false,
                fullPath,
                "ReparsePointBlocked",
                null,
                null,
                $"Plugin file or immediate module directory '{fullPath}' is an NTFS symlink or reparse point, which is prohibited.");
        }

        var normalizedAllowlist = allowedThumbprints
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(NormalizeThumbprint)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (normalizedAllowlist.Count == 0)
        {
            return new SignatureVerificationResult(
                false,
                fullPath,
                "EmptyAllowlist",
                null,
                null,
                "AllowedCodeSigningThumbprints is empty; fail-closed policy blocks all plugin execution.");
        }

        try
        {
            var iss = InitialSessionState.CreateDefault();
            using var runspace = RunspaceFactory.CreateRunspace(iss);
            runspace.Open();
            using var ps = PowerShell.Create(runspace);
            ps.AddCommand("Get-AuthenticodeSignature")
              .AddParameter("LiteralPath", fullPath);

            var results = ps.Invoke();
            if (ps.HadErrors || results.Count == 0)
            {
                var errorDetail = ps.Streams.Error.Count > 0
                    ? string.Join("; ", ps.Streams.Error.Select(e => e.ToString()))
                    : "Get-AuthenticodeSignature returned no signature object.";
                return new SignatureVerificationResult(
                    false,
                    fullPath,
                    "SignatureInspectionError",
                    null,
                    null,
                    errorDetail);
            }

            if (results[0].BaseObject is not Signature signature)
            {
                return new SignatureVerificationResult(
                    false,
                    fullPath,
                    "InvalidSignatureObject",
                    null,
                    null,
                    "Get-AuthenticodeSignature did not return a Signature object.");
            }

            var signerThumb = signature.SignerCertificate is not null
                ? NormalizeThumbprint(signature.SignerCertificate.Thumbprint)
                : null;
            var signerSubject = signature.SignerCertificate?.Subject;

            if (signature.Status != SignatureStatus.Valid)
            {
                return new SignatureVerificationResult(
                    false,
                    fullPath,
                    signature.Status.ToString(),
                    signerThumb,
                    signerSubject,
                    $"Authenticode status is '{signature.Status}': {signature.StatusMessage}");
            }

            if (string.IsNullOrEmpty(signerThumb) || !normalizedAllowlist.Contains(signerThumb))
            {
                return new SignatureVerificationResult(
                    false,
                    fullPath,
                    "UntrustedThumbprint",
                    signerThumb,
                    signerSubject,
                    $"Signer thumbprint '{signerThumb ?? "<none>"}' is not in AllowedCodeSigningThumbprints.");
            }

            if (requireTimestamp && signature.TimeStamperCertificate is null)
            {
                return new SignatureVerificationResult(
                    false,
                    fullPath,
                    "MissingTimestamp",
                    signerThumb,
                    signerSubject,
                    "Signature is valid but lacks a required countersignature timestamp.");
            }

            return new SignatureVerificationResult(
                true,
                fullPath,
                signature.Status.ToString(),
                signerThumb,
                signerSubject,
                "Authenticode signature and thumbprint allowlist verified.");
        }
        catch (Exception ex)
        {
            return new SignatureVerificationResult(
                false,
                fullPath,
                "VerificationException",
                null,
                null,
                $"Exception during Authenticode verification: {ex.Message}");
        }
    }

    public SignatureVerificationResult VerifyAndEnforce(
        string filePath,
        CoreSecurityConfig config,
        JobContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        var result = VerifyFile(
            filePath,
            config.Environment.AllowedCodeSigningThumbprints,
            config.Environment.RequireTimestampOnSignature);

        if (!result.IsValid)
        {
            EmitBlockedAuditEvent(_auditLogger, result, context);
            throw new PluginSecurityException(filePath, result);
        }

        return result;
    }

    internal static void EmitBlockedAuditEvent(
        IAuditLogger? auditLogger,
        SignatureVerificationResult result,
        JobContext? context = null)
    {
        auditLogger?.Log(new AuditEvent
        {
            EventId = WorkbenchEventIds.PluginSignatureBlocked,
            Severity = AuditSeverity.Critical,
            Category = "PluginSecurity",
            Message = $"Blocked plugin '{Path.GetFileName(result.FilePath)}' due to failed Authenticode verification ({result.Status}): {result.Reason}",
            OperatorSam = context?.OperatorSam ?? string.Empty,
            SessionId = context?.RdpSessionId ?? 0,
            MachineName = context?.MachineName ?? Environment.MachineName,
            CorrelationId = context?.CorrelationId,
            ActionName = "VerifyAuthenticodeSignature",
            Target = result.FilePath,
            Outcome = "blocked",
            Details = new Dictionary<string, object?>
            {
                ["verification_status"] = result.Status,
                ["signer_thumbprint"] = result.SignerThumbprint,
                ["signer_subject"] = result.SignerSubject,
                ["reason"] = result.Reason
            }
        });
    }

    private static string NormalizeThumbprint(string thumbprint)
        => thumbprint.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace(":", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToUpperInvariant();
}
