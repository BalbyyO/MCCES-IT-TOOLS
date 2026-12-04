using System.Security.Cryptography;
using Workbench.Core.Security;
using Xunit;

namespace Workbench.Tests;

public sealed class DpapiSecretProtectorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DpapiSecretProtector _protector = new();

    public DpapiSecretProtectorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mcces-dpapi-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Dpapi_ProtectsAndUnprotectsSecretFileWithAutoDetection()
    {
        var secretFile = Path.Combine(_tempDir, "cucm-secret.bin");
        const string expectedSecret = "CUCM-AppUser-SuperSecret!2026";

        _protector.ProtectSecretToFile(
            secretFile,
            expectedSecret,
            SecretProtectionMode.Dpapi,
            DataProtectionScope.CurrentUser);

        var rawBytes = File.ReadAllBytes(secretFile);
        Assert.Equal(SecretProtectionMode.Dpapi, DpapiSecretProtector.DetectProtectionMode(rawBytes));

        var actualSecret = _protector.UnprotectSecretFile(
            secretFile,
            SecretProtectionMode.Auto,
            DataProtectionScope.CurrentUser);

        Assert.Equal(expectedSecret, actualSecret);
    }

    [Fact]
    public void DpapiNg_ProtectsAndUnprotectsSecretForLocalUserDescriptor()
    {
        var secretFile = Path.Combine(_tempDir, "cucm-secret-ng.bin");
        const string expectedSecret = "CUCM-DPAPI-NG-Secret!2026";

        _protector.ProtectSecretToFile(
            secretFile,
            expectedSecret,
            SecretProtectionMode.DpapiNg,
            protectionDescriptor: "LOCAL=user");

        var rawBytes = File.ReadAllBytes(secretFile);
        Assert.Equal(SecretProtectionMode.DpapiNg, DpapiSecretProtector.DetectProtectionMode(rawBytes));

        var actualSecret = _protector.UnprotectSecretFile(secretFile, SecretProtectionMode.Auto);
        Assert.Equal(expectedSecret, actualSecret);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}
