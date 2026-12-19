using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Logging;
using Workbench.PluginHost;
using Xunit;

namespace Workbench.Tests;

public sealed class PluginHostTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _pluginsDir;
    private readonly string _logDir;

    public PluginHostTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mcces-plugin-tests-{Guid.NewGuid():N}");
        _pluginsDir = Path.Combine(_tempRoot, "Plugins");
        _logDir = Path.Combine(_tempRoot, "Logs");
        Directory.CreateDirectory(_pluginsDir);
        Directory.CreateDirectory(_logDir);
    }

    [Fact]
    public void AuthenticodeVerifier_RejectsUnsignedPluginAndLogsCriticalEvent1010()
    {
        var pluginFile = CreateSamplePluginModule("UnsignedPlugin");
        var auditLogger = new RecordingAuditLogger();
        var config = CreateSecurityConfig(["0000000000000000000000000000000000000000"]);
        var verifier = new AuthenticodeVerifier(auditLogger);

        var ex = Assert.Throws<PluginSecurityException>(() => verifier.VerifyAndEnforce(pluginFile, config));
        Assert.False(ex.VerificationResult.IsValid);

        var evt = Assert.Single(auditLogger.Events);
        Assert.Equal(WorkbenchEventIds.PluginSignatureBlocked, evt.EventId);
        Assert.Equal(AuditSeverity.Critical, evt.Severity);
    }

    [Fact]
    public async Task PowerShellPluginRunner_BlocksUnsignedPluginOnDiscoverAndInvokeAndLogsEvent1010()
    {
        var pluginFile = CreateSamplePluginModule("BlockedPlugin");
        var auditLogger = new RecordingAuditLogger();
        var config = CreateSecurityConfig(["AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"]);
        var runner = new PowerShellPluginRunner(config, auditLogger, new AuthenticodeVerifier(auditLogger));

        var discovered = runner.DiscoverPlugins(_pluginsDir);
        Assert.Empty(discovered);
        Assert.Contains(auditLogger.Events, e =>
            e.EventId == WorkbenchEventIds.PluginSignatureBlocked &&
            e.Severity == AuditSeverity.Critical);

        var fakeManifest = new PluginManifest
        {
            Id = "blocked-plugin",
            Name = "BlockedPlugin",
            Version = "1.0.0",
            ModulePath = pluginFile
        };

        var context = CreateJobContext();
        await Assert.ThrowsAsync<PluginSecurityException>(() =>
            runner.InvokeActionAsync(fakeManifest, context, "TestAction"));
    }

    [Fact]
    public void PowerShellPluginRunner_InjectedTamperFailureBlocksAndLogsEvent1010()
    {
        CreateSamplePluginModule("TamperedPlugin");
        var auditLogger = new RecordingAuditLogger();
        var config = CreateSecurityConfig(["AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"]);
        var failingVerifier = new StubSignatureVerifier(isValid: false, status: "HashMismatch", reason: "Script hash mismatch.");
        var runner = new PowerShellPluginRunner(config, auditLogger, failingVerifier);

        var discovered = runner.DiscoverPlugins(_pluginsDir);
        Assert.Empty(discovered);

        var blockedEvent = Assert.Single(auditLogger.Events);
        Assert.Equal(WorkbenchEventIds.PluginSignatureBlocked, blockedEvent.EventId);
        Assert.Equal(AuditSeverity.Critical, blockedEvent.Severity);
        Assert.Contains("HashMismatch", blockedEvent.Message);
    }

    [Fact]
    public async Task PowerShellPluginRunner_ExecutesThreeFunctionContractAndLogsWithoutTransientSecrets()
    {
        CreateSamplePluginModule("SampleTool");
        var fileAuditLogger = new AuditLogger(
            new AuditLoggingConfig { LogDirectory = _logDir },
            "lead.admin",
            sessionId: 12);

        var config = CreateSecurityConfig(["AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"]);
        var passingVerifier = new StubSignatureVerifier(isValid: true, status: "Valid", reason: "Trusted test stub.");
        var runner = new PowerShellPluginRunner(config, fileAuditLogger, passingVerifier);

        var manifests = runner.DiscoverPlugins(_pluginsDir);
        var manifest = Assert.Single(manifests);
        Assert.Equal("sample-tool", manifest.Id);
        Assert.Equal("Sample Tool", manifest.Name);
        Assert.Contains("CreateUser", manifest.SupportedActions);

        var context = CreateJobContext();
        var preFlightResults = await runner.RunPreFlightAsync(manifest, context);
        var preFlight = Assert.Single(preFlightResults);
        Assert.True(preFlight.Success);
        Assert.Equal("PreFlight", preFlight.StepName);

        var actionResults = await runner.InvokeActionAsync(manifest, context, "CreateUser");
        var action = Assert.Single(actionResults);
        Assert.True(action.Success);
        Assert.Equal("CreateUser", action.StepName);
        Assert.NotNull(action.TransientSecrets);
        Assert.Equal("EPHEMERAL-PASS-999", action.TransientSecrets!["TempPassword"]);

        var logLines = File.ReadAllLines(fileAuditLogger.CurrentLogFilePath);
        Assert.Equal(2, logLines.Length);
        Assert.All(logLines, line =>
        {
            Assert.DoesNotContain("EPHEMERAL-PASS-999", line);
            Assert.DoesNotContain("transient_secrets", line);
        });
    }

    [Fact]
    public void PowerShellPluginRunner_DiscoversAllEightProductionPluginsWhenVerified()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MCCES-IT-TOOLS.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var repoPluginsDir = Path.Combine(dir!.FullName, "plugins");
        Assert.True(Directory.Exists(repoPluginsDir));

        var auditLogger = new RecordingAuditLogger();
        var config = CreateSecurityConfig(["AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"]);
        var passingVerifier = new StubSignatureVerifier(isValid: true, status: "Valid", reason: "Test discovery stub.");
        var runner = new PowerShellPluginRunner(config, auditLogger, passingVerifier);

        var manifests = runner.DiscoverPlugins(repoPluginsDir);
        var ids = manifests.Select(m => m.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        Assert.Equal(["Mod.ADComputers", "Mod.ADGPO", "Mod.ADRecovery", "Mod.ADUsers", "Mod.CiscoCUCM", "Mod.DHCP", "Mod.DNS", "Mod.Exchange"], ids);

        var gpo = manifests.Single(m => m.Id == "Mod.ADGPO");
        var dns = manifests.Single(m => m.Id == "Mod.DNS");
        Assert.Contains("ReadOnly", gpo.Capabilities, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("ReadOnly", dns.Capabilities, StringComparer.OrdinalIgnoreCase);
    }

    private string CreateSamplePluginModule(string name)
    {
        var dir = Path.Combine(_pluginsDir, name);
        Directory.CreateDirectory(dir);
        var psm1Path = Path.Combine(dir, $"{name}.psm1");

        const string script = """
function Get-PluginManifest {
    [CmdletBinding()]
    param()
    return @{
        Id = 'sample-tool'
        Name = 'Sample Tool'
        Version = '1.0.0'
        Description = 'Test plugin for Phase 1'
        Author = 'Workbench'
        Category = 'Testing'
        RequiresElevation = $false
        RequiredRoles = @('ItAdmin')
        SupportedActions = @('CreateUser')
    }
}

function Test-PluginPreFlight {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        $Context
    )
    return @{
        PluginId = 'sample-tool'
        StepName = 'PreFlight'
        Success = $true
        Status = 'Ready'
        EventId = 2000
        Severity = 'Info'
        Message = "PreFlight passed for $($Context.OperatorSam)"
        Target = $Context.MachineName
        Details = @{ what_if = $Context.WhatIf }
    }
}

function Invoke-PluginAction {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        $Context,
        [Parameter(Mandatory = $true)]
        [string]$ActionName
    )
    return @{
        PluginId = 'sample-tool'
        StepName = $ActionName
        Success = $true
        Status = 'Completed'
        EventId = 2000
        Severity = 'Info'
        Message = "Executed $ActionName"
        Target = 'target-obj'
        Details = @{ course = $Context.CourseCode }
        TransientSecrets = @{ TempPassword = 'EPHEMERAL-PASS-999' }
    }
}

Export-ModuleMember -Function Get-PluginManifest, Test-PluginPreFlight, Invoke-PluginAction
""";

        File.WriteAllText(psm1Path, script);
        return psm1Path;
    }

    private static CoreSecurityConfig CreateSecurityConfig(IReadOnlyList<string> thumbprints) => new()
    {
        Environment = new EnvironmentSecurityConfig
        {
            DomainFqdn = "corp.example.mil",
            AllowedCodeSigningThumbprints = thumbprints,
            RequireAuthenticodeForPlugins = true
        }
    };

    private static JobContext CreateJobContext() => new()
    {
        CorrelationId = Guid.NewGuid(),
        OperatorSam = "lead.admin",
        RdpSessionId = 12,
        MachineName = "JUMPBOX-01",
        CourseCode = "CRSA",
        WhatIf = true
    };

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private sealed class StubSignatureVerifier(bool isValid, string status, string reason) : ISignatureVerifier
    {
        public SignatureVerificationResult VerifyFile(
            string filePath,
            IReadOnlyCollection<string> allowedThumbprints,
            bool requireTimestamp = false)
        {
            return new SignatureVerificationResult(
                isValid,
                filePath,
                status,
                isValid ? allowedThumbprints.FirstOrDefault() : null,
                isValid ? "CN=Test Code Signing" : null,
                reason);
        }
    }

    private sealed class RecordingAuditLogger : IAuditLogger
    {
        public string CurrentLogFilePath => string.Empty;
        public List<AuditEvent> Events { get; } = [];

        public void Log(AuditEvent auditEvent) => Events.Add(auditEvent);

        public void LogPluginResult(JobContext context, PluginStepResult result) { }
    }
}
