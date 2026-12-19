using System.Diagnostics;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Core.Import;
using Workbench.Core.Logging;
using Workbench.Core.Validation;
using Workbench.PluginHost;
using Xunit;

namespace Workbench.Tests;

public sealed class SecurityHardeningV101Tests : IDisposable
{
    private readonly string _tempDir;

    public SecurityHardeningV101Tests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mcces-v101-sec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Theory]
    [InlineData("dc01.corp.example.mil", true)]
    [InlineData("dc01.corp.example.local", true)]
    [InlineData("cucm-pub01.corp.example.mil", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("::1", false)]
    [InlineData("localhost", false)]
    [InlineData("evil.localhost", false)]
    [InlineData("printer.local", false)]
    [InlineData("dc01.corp.example.mil/axl", false)]
    [InlineData("user@dc01.corp.example.mil", false)]
    [InlineData("singlelabel", false)]
    public void EndpointValidator_BlocksLoopbackIpLiteralsAndUrlInjection_AllowsValidFqdn(string candidate, bool expectedValid)
    {
        var isValid = EndpointValidator.TryValidateFqdn(candidate, out var error);
        Assert.Equal(expectedValid, isValid);
        if (!expectedValid)
        {
            Assert.False(string.IsNullOrWhiteSpace(error));
        }
    }

    [Fact]
    public void RosterImporter_FlagsFormulaInjectionPayloadsWithExplicitDiagnostic()
    {
        var importer = new RosterImporter();
        var csv = """
            EDIPI,FirstName,LastName,Rank,Component,CourseCode
            1234567890,=CMD|' /C calc'!A0,Smith,Sgt,Active,CRSA
            2345678901,Alice,@SUM(1+1),Cpl,Active,CRSA
            """;

        var result = importer.ImportCsvContent(csv);

        Assert.Empty(result.ValidRows);
        Assert.Contains(result.Diagnostics, d => d.Code == "FORMULA_INJECTION_BLOCKED" && d.ColumnName == "FirstName");
        Assert.Contains(result.Diagnostics, d => d.Code == "FORMULA_INJECTION_BLOCKED" && d.ColumnName == "LastName");
    }

    [Fact]
    public void RosterImporter_RejectsOversizedFilesAboveMaxLimit()
    {
        var bigFile = Path.Combine(_tempDir, "oversized.csv");
        using (var fs = File.Create(bigFile))
        {
            fs.SetLength(RosterImporter.MaxImportFileBytes + 1024);
        }

        var importer = new RosterImporter();
        var ex = Assert.Throws<InvalidDataException>(() => importer.ImportCsv(bigFile));
        Assert.Contains("exceeds", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PowerShellPluginRunner_BlocksDirectoryJunctionPluginAndEmitsEvent1010()
    {
        var pluginsRoot = Path.Combine(_tempDir, "plugins");
        var externalTarget = Path.Combine(_tempDir, "external_plugin_payload");
        var junctionDir = Path.Combine(pluginsRoot, "Mod.JunctionEvil");

        Directory.CreateDirectory(pluginsRoot);
        Directory.CreateDirectory(externalTarget);
        File.WriteAllText(
            Path.Combine(externalTarget, "Mod.JunctionEvil.psm1"),
            "function Get-PluginManifest { @{ Id='evil'; Name='Evil'; Version='1.0.1' } }");

        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionDir}\" \"{externalTarget}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var proc = Process.Start(psi);
        Assert.NotNull(proc);
        proc!.WaitForExit(5000);
        Assert.Equal(0, proc.ExitCode);

        var recorder = new RecordingAuditLogger();
        var secConfig = new CoreSecurityConfig
        {
            Environment = new EnvironmentSecurityConfig
            {
                AllowedCodeSigningThumbprints = ["AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"],
                RequireAuthenticodeForPlugins = true
            }
        };

        var runner = new PowerShellPluginRunner(secConfig, recorder, new AlwaysAllowVerifier());
        var discovered = runner.DiscoverPlugins(pluginsRoot);

        Assert.Empty(discovered);
        Assert.Contains(recorder.Events, e =>
            e.EventId == WorkbenchEventIds.PluginSignatureBlocked &&
            e.Severity == AuditSeverity.Critical);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                // Unlink junction safely before recursive delete
                var junctionDir = Path.Combine(_tempDir, "plugins", "Mod.JunctionEvil");
                if (Directory.Exists(junctionDir))
                {
                    Directory.Delete(junctionDir, recursive: false);
                }

                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private sealed class AlwaysAllowVerifier : ISignatureVerifier
    {
        public SignatureVerificationResult VerifyFile(string filePath, IReadOnlyCollection<string> allowedThumbprints, bool requireTimestamp = false)
            => new(true, filePath, "Valid", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", null, "Test stub.");
    }

    private sealed class RecordingAuditLogger : IAuditLogger
    {
        public List<AuditEvent> Events { get; } = [];
        public string CurrentLogFilePath => Path.GetTempFileName();
        public void Log(AuditEvent auditEvent) => Events.Add(auditEvent);
        public void LogPluginResult(JobContext context, PluginStepResult stepResult) { }
    }
}
