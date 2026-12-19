using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Workbench.Core.Security;

/// <summary>
/// Windows DPAPI (<see cref="ProtectedData"/>) and DPAPI-NG (<c>ncrypt.dll</c>) secret protection wrapper
/// for decrypting the CUCM Application User secret file without plaintext storage.
/// </summary>
public sealed partial class DpapiSecretProtector : ISecretProtector
{
    private const uint NcryptSilentFlag = 0x00000040;
    private static readonly byte[] ClassicDpapiMagicPrefix = [0x01, 0x00, 0x00, 0x00, 0xD0, 0x8C, 0x9D, 0xDF];

    public byte[] ProtectDpapi(
        string plaintext,
        DataProtectionScope scope = DataProtectionScope.LocalMachine,
        byte[]? optionalEntropy = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(plaintext);

        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            return ProtectedData.Protect(plaintextBytes, optionalEntropy, scope);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public string UnprotectDpapi(
        byte[] protectedBytes,
        DataProtectionScope scope = DataProtectionScope.LocalMachine,
        byte[]? optionalEntropy = null)
    {
        ArgumentNullException.ThrowIfNull(protectedBytes);
        if (protectedBytes.Length == 0)
        {
            throw new ArgumentException("Protected payload cannot be empty.", nameof(protectedBytes));
        }

        var plaintextBytes = ProtectedData.Unprotect(protectedBytes, optionalEntropy, scope);
        try
        {
            return Encoding.UTF8.GetString(plaintextBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public byte[] ProtectDpapiNg(string plaintext, string protectionDescriptor = "LOCAL=machine")
    {
        ArgumentException.ThrowIfNullOrEmpty(plaintext);
        ArgumentException.ThrowIfNullOrWhiteSpace(protectionDescriptor);

        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var descriptorHandle = nint.Zero;
        var protectedBlobPtr = nint.Zero;

        try
        {
            var status = NativeMethods.NCryptCreateProtectionDescriptor(
                protectionDescriptor,
                0,
                out descriptorHandle);
            ThrowIfFailed(status, nameof(NativeMethods.NCryptCreateProtectionDescriptor));

            status = NativeMethods.NCryptProtectSecret(
                descriptorHandle,
                NcryptSilentFlag,
                plaintextBytes,
                (uint)plaintextBytes.Length,
                nint.Zero,
                nint.Zero,
                out protectedBlobPtr,
                out var protectedBlobSize);
            ThrowIfFailed(status, nameof(NativeMethods.NCryptProtectSecret));

            var result = new byte[checked((int)protectedBlobSize)];
            Marshal.Copy(protectedBlobPtr, result, 0, result.Length);
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
            if (protectedBlobPtr != nint.Zero)
            {
                NativeMethods.LocalFree(protectedBlobPtr);
            }

            if (descriptorHandle != nint.Zero)
            {
                _ = NativeMethods.NCryptCloseProtectionDescriptor(descriptorHandle);
            }
        }
    }

    public string UnprotectDpapiNg(byte[] protectedBytes)
    {
        ArgumentNullException.ThrowIfNull(protectedBytes);
        if (protectedBytes.Length == 0)
        {
            throw new ArgumentException("Protected payload cannot be empty.", nameof(protectedBytes));
        }

        var descriptorHandle = nint.Zero;
        var plaintextPtr = nint.Zero;
        byte[]? managedBuffer = null;

        try
        {
            var status = NativeMethods.NCryptUnprotectSecret(
                out descriptorHandle,
                NcryptSilentFlag,
                protectedBytes,
                (uint)protectedBytes.Length,
                nint.Zero,
                nint.Zero,
                out plaintextPtr,
                out var plaintextSize);
            ThrowIfFailed(status, nameof(NativeMethods.NCryptUnprotectSecret));

            var byteCount = checked((int)plaintextSize);
            managedBuffer = new byte[byteCount];
            Marshal.Copy(plaintextPtr, managedBuffer, 0, byteCount);
            return Encoding.UTF8.GetString(managedBuffer);
        }
        finally
        {
            if (managedBuffer is not null)
            {
                CryptographicOperations.ZeroMemory(managedBuffer);
            }

            if (plaintextPtr != nint.Zero)
            {
                NativeMethods.LocalFree(plaintextPtr);
            }

            if (descriptorHandle != nint.Zero)
            {
                _ = NativeMethods.NCryptCloseProtectionDescriptor(descriptorHandle);
            }
        }
    }

    public void ProtectSecretToFile(
        string filePath,
        string plaintext,
        SecretProtectionMode mode = SecretProtectionMode.Dpapi,
        DataProtectionScope scope = DataProtectionScope.LocalMachine,
        string protectionDescriptor = "LOCAL=machine",
        byte[]? optionalEntropy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var encrypted = mode switch
        {
            SecretProtectionMode.Dpapi => ProtectDpapi(plaintext, scope, optionalEntropy),
            SecretProtectionMode.DpapiNg => ProtectDpapiNg(plaintext, protectionDescriptor),
            SecretProtectionMode.Auto => ProtectDpapi(plaintext, scope, optionalEntropy),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };

        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(filePath, encrypted);
    }

    public string UnprotectSecretFile(
        string filePath,
        SecretProtectionMode mode = SecretProtectionMode.Auto,
        DataProtectionScope scope = DataProtectionScope.LocalMachine,
        byte[]? optionalEntropy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var safePath = PathSafetyValidator.EnsureSafeLocalPath(filePath);
        if (!File.Exists(safePath))
        {
            throw new FileNotFoundException("Encrypted secret file not found.", safePath);
        }

        var protectedBytes = File.ReadAllBytes(safePath);
        var effectiveMode = mode == SecretProtectionMode.Auto
            ? DetectProtectionMode(protectedBytes)
            : mode;

        return effectiveMode switch
        {
            SecretProtectionMode.Dpapi => UnprotectDpapi(protectedBytes, scope, optionalEntropy),
            SecretProtectionMode.DpapiNg => UnprotectDpapiNg(protectedBytes),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }

    public static SecretProtectionMode DetectProtectionMode(ReadOnlySpan<byte> payload)
    {
        if (payload.Length >= ClassicDpapiMagicPrefix.Length &&
            payload[..ClassicDpapiMagicPrefix.Length].SequenceEqual(ClassicDpapiMagicPrefix))
        {
            return SecretProtectionMode.Dpapi;
        }

        // DPAPI-NG blobs are ASN.1 DER CMS ContentInfo structures starting with SEQUENCE tag 0x30
        if (payload.Length > 2 && payload[0] == 0x30)
        {
            return SecretProtectionMode.DpapiNg;
        }

        return SecretProtectionMode.Dpapi;
    }

    private static void ThrowIfFailed(int status, string functionName)
    {
        if (status != 0)
        {
            throw new CryptographicException($"{functionName} failed with NTSTATUS/SECURITY_STATUS 0x{status:X8}.", new Win32Exception(status));
        }
    }

    private static partial class NativeMethods
    {
        [LibraryImport("ncrypt.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial int NCryptCreateProtectionDescriptor(
            string pwszDescriptorString,
            uint dwFlags,
            out nint phDescriptor);

        [LibraryImport("ncrypt.dll")]
        internal static partial int NCryptCloseProtectionDescriptor(nint hDescriptor);

        [LibraryImport("ncrypt.dll")]
        internal static partial int NCryptProtectSecret(
            nint hDescriptor,
            uint dwFlags,
            byte[] pbData,
            uint cbData,
            nint pMemPara,
            nint hWnd,
            out nint ppbProtectedBlob,
            out uint pcbProtectedBlob);

        [LibraryImport("ncrypt.dll")]
        internal static partial int NCryptUnprotectSecret(
            out nint phDescriptor,
            uint dwFlags,
            byte[] pbProtectedBlob,
            uint cbProtectedBlob,
            nint pMemPara,
            nint hWnd,
            out nint ppbData,
            out uint pcbData);

        [LibraryImport("kernel32.dll")]
        internal static partial nint LocalFree(nint hMem);
    }
}
