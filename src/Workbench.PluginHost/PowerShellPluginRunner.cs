using System.Diagnostics;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Logging;

namespace Workbench.PluginHost;

/// <summary>
/// Discovers PowerShell 7.6 plugins under <c>Plugins/</c>, enforces Authenticode signature verification
/// prior to import, invokes the standard 3-function plugin contract (<c>Get-PluginManifest</c>,
/// <c>Test-PluginPreFlight</c>, <c>Invoke-PluginAction</c>), and logs every result to <see cref="IAuditLogger"/>.
/// </summary>
public sealed class PowerShellPluginRunner
{
    public const string GetManifestFunction = "Get-PluginManifest";
    public const string PreFlightFunction = "Test-PluginPreFlight";
    public const string InvokeActionFunction = "Invoke-PluginAction";

    private readonly CoreSecurityConfig _securityConfig;
    private readonly IAuditLogger _auditLogger;
    private readonly ISignatureVerifier _signatureVerifier;

    public PowerShellPluginRunner(
        CoreSecurityConfig securityConfig,
        IAuditLogger auditLogger,
        ISignatureVerifier? signatureVerifier = null)
    {
        _securityConfig = securityConfig ?? throw new ArgumentNullException(nameof(securityConfig));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
        _signatureVerifier = signatureVerifier ?? new AuthenticodeVerifier(_auditLogger);
    }

    /// <summary>
    /// Discovers plugins under <paramref name="pluginsRootDirectory"/>, verifies all <c>.psd1</c>/<c>.psm1</c>
    /// signatures before import (blocking and logging Event ID 1010 on failure), and reads each manifest.
    /// </summary>
    public IReadOnlyList<PluginManifest> DiscoverPlugins(string pluginsRootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginsRootDirectory);
        if (!Directory.Exists(pluginsRootDirectory))
        {
            return [];
        }

        var candidates = CollectPluginCandidates(pluginsRootDirectory, _auditLogger);
        var manifests = new List<PluginManifest>();

        foreach (var candidate in candidates)
        {
            if (!TryVerifyCandidateFiles(candidate.FilesToVerify, context: null, out _))
            {
                continue;
            }

            try
            {
                var manifest = LoadManifestFromVerifiedModule(candidate.ImportTargetPath, candidate.ModulePath, candidate.ManifestPath);
                manifests.Add(manifest);
            }
            catch (Exception ex)
            {
                _auditLogger.Log(new AuditEvent
                {
                    EventId = WorkbenchEventIds.HighImpactActionFailure,
                    Severity = AuditSeverity.Error,
                    Category = "PluginDiscovery",
                    Message = $"Failed to load manifest from verified plugin '{Path.GetFileName(candidate.ImportTargetPath)}': {ex.Message}",
                    ActionName = GetManifestFunction,
                    Target = candidate.ImportTargetPath,
                    Outcome = "failure"
                });
            }
        }

        return manifests;
    }

    public Task<IReadOnlyList<PluginStepResult>> RunPreFlightAsync(
        PluginManifest plugin,
        JobContext context,
        CancellationToken cancellationToken = default)
        => RunPreFlightAsync(plugin, context, items: null, config: null, cancellationToken);

    public Task<IReadOnlyList<PluginStepResult>> RunPreFlightAsync(
        PluginManifest plugin,
        JobContext context,
        IReadOnlyList<object?>? items,
        object? config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(context);

        return Task.Run(
            () => ExecuteStepFunction(
                plugin,
                context,
                PreFlightFunction,
                actionName: context.ActionName,
                items: items,
                config: config,
                cancellationToken),
            cancellationToken);
    }

    public Task<IReadOnlyList<PluginStepResult>> InvokeActionAsync(
        PluginManifest plugin,
        JobContext context,
        string actionName,
        CancellationToken cancellationToken = default)
        => InvokeActionAsync(plugin, context, actionName, items: null, config: null, cancellationToken);

    public Task<IReadOnlyList<PluginStepResult>> InvokeActionAsync(
        PluginManifest plugin,
        JobContext context,
        string actionName,
        IReadOnlyList<object?>? items,
        object? config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName);

        return Task.Run(
            () => ExecuteStepFunction(
                plugin,
                context,
                InvokeActionFunction,
                actionName,
                items,
                config,
                cancellationToken),
            cancellationToken);
    }

    private IReadOnlyList<PluginStepResult> ExecuteStepFunction(
        PluginManifest plugin,
        JobContext context,
        string functionName,
        string? actionName,
        IReadOnlyList<object?>? items,
        object? config,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var filesToVerify = ResolveFilesToVerify(plugin);
        if (!TryVerifyCandidateFiles(filesToVerify, context, out var failedResult))
        {
            throw new PluginSecurityException(failedResult!.FilePath, failedResult);
        }

        var importTarget = !string.IsNullOrWhiteSpace(plugin.ManifestPath) && File.Exists(plugin.ManifestPath)
            ? plugin.ManifestPath!
            : plugin.ModulePath;

        var stopwatch = Stopwatch.StartNew();
        var stepResults = new List<PluginStepResult>();

        using var runspace = CreateVerifiedRunspace();
        using var ps = PowerShell.Create(runspace);
        using var cancelRegistration = cancellationToken.Register(() =>
        {
            try
            {
                ps.Stop();
            }
            catch
            {
                // Ignore stop errors if pipeline already finished
            }
        });

        ImportVerifiedModule(ps, importTarget);

        var effectiveContext = !string.IsNullOrWhiteSpace(actionName) && string.IsNullOrWhiteSpace(context.ActionName)
            ? context with { ActionName = actionName }
            : context;

        var declaredParams = GetCommandParameterNames(ps, functionName);

        ps.Commands.Clear();
        ps.Streams.Error.Clear();
        ps.AddCommand(functionName)
          .AddParameter("Context", effectiveContext);

        if (declaredParams.Contains("Items"))
        {
            ps.AddParameter("Items", items?.ToArray() ?? []);
        }

        if (declaredParams.Contains("Config") && config is not null)
        {
            ps.AddParameter("Config", config);
        }

        if (!string.IsNullOrWhiteSpace(actionName) && declaredParams.Contains("ActionName"))
        {
            ps.AddParameter("ActionName", actionName);
        }

        var output = ps.Invoke();
        stopwatch.Stop();

        foreach (var item in output)
        {
            var mapped = PowerShellContractMapper.MapStepResult(
                item,
                plugin.Id,
                actionName ?? functionName);

            if (mapped.Duration == TimeSpan.Zero)
            {
                mapped = mapped with { Duration = stopwatch.Elapsed };
            }

            stepResults.Add(mapped);
            _auditLogger.LogPluginResult(context, mapped);
        }

        if (ps.HadErrors || (stepResults.Count == 0 && ps.Streams.Error.Count > 0))
        {
            foreach (var errorRecord in ps.Streams.Error)
            {
                var errorResult = new PluginStepResult
                {
                    PluginId = plugin.Id,
                    StepName = actionName ?? functionName,
                    Success = false,
                    Status = "PowerShellError",
                    EventId = WorkbenchEventIds.HighImpactActionFailure,
                    Severity = AuditSeverity.Error,
                    Message = errorRecord.ToString(),
                    Target = importTarget,
                    Duration = stopwatch.Elapsed
                };

                stepResults.Add(errorResult);
                _auditLogger.LogPluginResult(context, errorResult);
            }
        }

        return stepResults;
    }

    private PluginManifest LoadManifestFromVerifiedModule(string importTargetPath, string modulePath, string? manifestPath)
    {
        using var runspace = CreateVerifiedRunspace();
        using var ps = PowerShell.Create(runspace);

        ImportVerifiedModule(ps, importTargetPath);

        ps.Commands.Clear();
        ps.Streams.Error.Clear();
        ps.AddCommand(GetManifestFunction);

        var output = ps.Invoke();
        if (ps.HadErrors || output.Count == 0)
        {
            var errorText = ps.Streams.Error.Count > 0
                ? string.Join("; ", ps.Streams.Error.Select(e => e.ToString()))
                : $"{GetManifestFunction} returned no manifest output.";
            throw new InvalidOperationException(errorText);
        }

        return PowerShellContractMapper.MapManifest(output[0], modulePath, manifestPath);
    }

    private static HashSet<string> GetCommandParameterNames(PowerShell ps, string commandName)
    {
        ps.Commands.Clear();
        ps.Streams.Error.Clear();
        ps.AddCommand("Get-Command").AddParameter("Name", commandName);
        var cmdInfo = ps.Invoke().FirstOrDefault()?.BaseObject as CommandInfo;
        return cmdInfo is not null
            ? new HashSet<string>(cmdInfo.Parameters.Keys, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private Runspace CreateVerifiedRunspace()
    {
        var iss = InitialSessionState.CreateDefault();
        // When production Authenticode enforcement is active, lock the runspace execution policy to AllSigned;
        // stubbed unit-test runs keep Bypass when an injected ISignatureVerifier test double is used.
        iss.ExecutionPolicy = _securityConfig.Environment.RequireAuthenticodeForPlugins && _signatureVerifier is AuthenticodeVerifier
            ? Microsoft.PowerShell.ExecutionPolicy.AllSigned
            : Microsoft.PowerShell.ExecutionPolicy.Bypass;

        var runspace = RunspaceFactory.CreateRunspace(iss);
        runspace.Open();
        return runspace;
    }

    private static void ImportVerifiedModule(PowerShell ps, string moduleOrManifestPath)
    {
        ps.Commands.Clear();
        ps.Streams.Error.Clear();
        ps.AddCommand("Import-Module")
          .AddParameter("Name", moduleOrManifestPath)
          .AddParameter("Force", true)
          .AddParameter("DisableNameChecking", true)
          .AddParameter("ErrorAction", ActionPreference.Stop);
        ps.Invoke();

        if (ps.HadErrors)
        {
            var errors = string.Join("; ", ps.Streams.Error.Select(e => e.ToString()));
            throw new InvalidOperationException($"Import-Module failed for '{moduleOrManifestPath}': {errors}");
        }
    }

    private bool TryVerifyCandidateFiles(
        IReadOnlyList<string> filesToVerify,
        JobContext? context,
        out SignatureVerificationResult? failedResult)
    {
        if (!_securityConfig.Environment.RequireAuthenticodeForPlugins)
        {
            failedResult = null;
            return true;
        }

        foreach (var file in filesToVerify)
        {
            var verification = _signatureVerifier.VerifyFile(
                file,
                _securityConfig.Environment.AllowedCodeSigningThumbprints,
                _securityConfig.Environment.RequireTimestampOnSignature);

            if (!verification.IsValid)
            {
                AuthenticodeVerifier.EmitBlockedAuditEvent(_auditLogger, verification, context);
                failedResult = verification;
                return false;
            }
        }

        failedResult = null;
        return true;
    }

    private static IReadOnlyList<string> ResolveFilesToVerify(PluginManifest plugin)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(plugin.ModulePath))
        {
            files.Add(Path.GetFullPath(plugin.ModulePath));
        }

        if (!string.IsNullOrWhiteSpace(plugin.ManifestPath))
        {
            files.Add(Path.GetFullPath(plugin.ManifestPath));
        }

        var moduleDir = Path.GetDirectoryName(Path.GetFullPath(plugin.ModulePath));
        if (!string.IsNullOrWhiteSpace(moduleDir) && Directory.Exists(moduleDir))
        {
            // If the plugin resides in its own subdirectory (not directly in a shared root containing unrelated modules),
            // verify sibling .psm1/.psd1 scripts as well.
            var parentDirName = Path.GetFileName(moduleDir);
            if (!string.Equals(parentDirName, "Plugins", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var scriptFile in Directory.EnumerateFiles(moduleDir, "*.*", SearchOption.AllDirectories))
                {
                    var ext = Path.GetExtension(scriptFile);
                    if (ext.Equals(".psm1", StringComparison.OrdinalIgnoreCase) ||
                        ext.Equals(".psd1", StringComparison.OrdinalIgnoreCase))
                    {
                        files.Add(Path.GetFullPath(scriptFile));
                    }
                }
            }
        }

        return files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<PluginCandidate> CollectPluginCandidates(string pluginsRootDirectory, IAuditLogger auditLogger)
    {
        var candidates = new List<PluginCandidate>();
        var rootFull = Path.GetFullPath(pluginsRootDirectory);
        var rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;

        foreach (var subDir in Directory.EnumerateDirectories(rootFull, "*", SearchOption.TopDirectoryOnly)
                     .OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var fullSubDir = Path.GetFullPath(subDir);
            if ((File.GetAttributes(fullSubDir) & FileAttributes.ReparsePoint) != 0 ||
                !fullSubDir.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                AuthenticodeVerifier.EmitBlockedAuditEvent(
                    auditLogger,
                    new SignatureVerificationResult(
                        false,
                        fullSubDir,
                        "ReparsePointBlocked",
                        null,
                        null,
                        $"Blocked plugin directory '{fullSubDir}' because it is an NTFS symlink/junction or escapes the plugins root."),
                    context: null);
                continue;
            }

            var dirName = Path.GetFileName(fullSubDir);
            var psd1Files = Directory.GetFiles(fullSubDir, "*.psd1", SearchOption.TopDirectoryOnly);
            var psm1Files = Directory.GetFiles(fullSubDir, "*.psm1", SearchOption.TopDirectoryOnly);

            var preferredManifest = psd1Files.FirstOrDefault(f =>
                string.Equals(Path.GetFileNameWithoutExtension(f), dirName, StringComparison.OrdinalIgnoreCase))
                ?? psd1Files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();

            var preferredModule = psm1Files.FirstOrDefault(f =>
                string.Equals(Path.GetFileNameWithoutExtension(f), dirName, StringComparison.OrdinalIgnoreCase))
                ?? psm1Files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();

            var importTarget = preferredManifest ?? preferredModule;
            if (importTarget is null)
            {
                continue;
            }

            var verifyList = Directory.EnumerateFiles(subDir, "*.*", SearchOption.AllDirectories)
                .Where(f =>
                {
                    var ext = Path.GetExtension(f);
                    return ext.Equals(".psm1", StringComparison.OrdinalIgnoreCase) ||
                           ext.Equals(".psd1", StringComparison.OrdinalIgnoreCase);
                })
                .Select(Path.GetFullPath)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();

            candidates.Add(new PluginCandidate(
                importTarget,
                preferredModule ?? importTarget,
                preferredManifest,
                verifyList));
        }

        foreach (var topLevelModule in Directory.GetFiles(rootFull, "*.psm1", SearchOption.TopDirectoryOnly)
                     .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var fullModule = Path.GetFullPath(topLevelModule);
            var siblingManifest = Path.ChangeExtension(fullModule, ".psd1");
            var manifestPath = File.Exists(siblingManifest) ? siblingManifest : null;

            var verifyList = new List<string> { fullModule };
            if (manifestPath is not null)
            {
                verifyList.Add(manifestPath);
            }

            candidates.Add(new PluginCandidate(
                manifestPath ?? fullModule,
                fullModule,
                manifestPath,
                verifyList));
        }

        return candidates;
    }

    private sealed record PluginCandidate(
        string ImportTargetPath,
        string ModulePath,
        string? ManifestPath,
        IReadOnlyList<string> FilesToVerify);
}
