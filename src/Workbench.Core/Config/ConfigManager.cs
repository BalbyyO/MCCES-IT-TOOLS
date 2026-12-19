using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Workbench.Contracts;
using Workbench.Contracts.Config;
using Workbench.Contracts.Models;
using Workbench.Contracts.Serialization;
using Workbench.Core.Logging;
using Workbench.Core.Security;

namespace Workbench.Core.Config;

/// <summary>
/// Two-tier configuration manager supporting SHA-256 optimistic concurrency, atomic saves,
/// 30-revision backup rotation, one-click rollback, out-of-band edit detection (Event ID 1036),
/// and <see cref="FileSystemWatcher"/> change notifications.
/// </summary>
public sealed class ConfigManager : IDisposable
{
    public const string CoreSecurityFileName = "core-security.json";
    public const string OperationalMappingsFileName = "operational-mappings.json";
    public const int DefaultMaxBackupRevisions = 30;

    private readonly string _configDirectory;
    private readonly string _backupDirectory;
    private readonly int _maxBackupRevisions;
    private readonly IAuditLogger? _auditLogger;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly Lock _watcherStateLock = new();
    private readonly Dictionary<ConfigTier, string> _lastObservedHashes = [];
    private readonly HashSet<ConfigTier> _internalSavesInFlight = [];
    private readonly FileSystemWatcher? _watcher;

    private long _backupSequence;
    private bool _disposed;

    public ConfigManager(
        string configDirectory,
        IAuditLogger? auditLogger = null,
        int maxBackupRevisions = DefaultMaxBackupRevisions,
        string backupSubdirectory = "Backups",
        bool enableFileWatcher = true,
        TimeProvider? timeProvider = null)
    {
        if (string.IsNullOrWhiteSpace(configDirectory))
        {
            throw new ArgumentException("Configuration directory cannot be empty.", nameof(configDirectory));
        }

        if (maxBackupRevisions < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxBackupRevisions), "At least 1 backup revision must be retained.");
        }

        _configDirectory = Path.GetFullPath(configDirectory);
        _backupDirectory = Path.IsPathRooted(backupSubdirectory)
            ? backupSubdirectory
            : Path.Combine(_configDirectory, string.IsNullOrWhiteSpace(backupSubdirectory) ? "Backups" : backupSubdirectory);
        _maxBackupRevisions = maxBackupRevisions;
        _auditLogger = auditLogger;
        _timeProvider = timeProvider ?? TimeProvider.System;

        Directory.CreateDirectory(_configDirectory);
        Directory.CreateDirectory(_backupDirectory);

        if (enableFileWatcher)
        {
            _watcher = new FileSystemWatcher(_configDirectory, "*.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };
            _watcher.Changed += OnWatcherEvent;
            _watcher.Created += OnWatcherEvent;
            _watcher.Renamed += OnWatcherRenamed;
        }
    }

    public string ConfigDirectory => _configDirectory;
    public string BackupDirectory => _backupDirectory;
    public string CoreSecurityPath => Path.Combine(_configDirectory, CoreSecurityFileName);
    public string OperationalMappingsPath => Path.Combine(_configDirectory, OperationalMappingsFileName);

    public event EventHandler<ConfigChangedEventArgs>? ConfigChanged;

    public string GetConfigPath(ConfigTier tier) => tier switch
    {
        ConfigTier.CoreSecurity => CoreSecurityPath,
        ConfigTier.OperationalMappings => OperationalMappingsPath,
        _ => throw new ArgumentOutOfRangeException(nameof(tier))
    };

    public static string GetSidecarHashPath(string configPath) => $"{configPath}.sha256";

    public static string ComputeSha256Hex(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return Convert.ToHexString(hash);
    }

    public Task<ConfigDocument<CoreSecurityConfig>> LoadCoreSecurityAsync(CancellationToken cancellationToken = default)
        => LoadTierAsync<CoreSecurityConfig>(ConfigTier.CoreSecurity, cancellationToken);

    public Task<ConfigDocument<OperationalMappingsConfig>> LoadOperationalMappingsAsync(CancellationToken cancellationToken = default)
        => LoadTierAsync<OperationalMappingsConfig>(ConfigTier.OperationalMappings, cancellationToken);

    public Task<ConfigDocument<CoreSecurityConfig>> SaveCoreSecurityAsync(
        CoreSecurityConfig config,
        string? expectedHash,
        bool isLeadAdmin = true,
        string? operatorSam = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (!isLeadAdmin)
        {
            throw new UnauthorizedAccessException("Only Lead Admins are authorized to modify core-security.json.");
        }

        return SaveTierAsync(
            ConfigTier.CoreSecurity,
            config,
            expectedHash,
            WorkbenchEventIds.CoreSecurityConfigSaved,
            AuditSeverity.Security,
            "Saved core-security.json configuration.",
            operatorSam,
            cancellationToken);
    }

    public Task<ConfigDocument<OperationalMappingsConfig>> SaveOperationalMappingsAsync(
        OperationalMappingsConfig config,
        string? expectedHash,
        string? operatorSam = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        return SaveTierAsync(
            ConfigTier.OperationalMappings,
            config,
            expectedHash,
            WorkbenchEventIds.OperationalConfigSaved,
            AuditSeverity.Info,
            "Saved operational-mappings.json configuration.",
            operatorSam,
            cancellationToken);
    }

    public IReadOnlyList<ConfigBackupInfo> ListBackups(ConfigTier tier)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!Directory.Exists(_backupDirectory))
        {
            return [];
        }

        var stem = GetBackupStem(tier);
        var pattern = $"{stem}.*.json";
        var files = Directory.GetFiles(_backupDirectory, pattern, SearchOption.TopDirectoryOnly);

        var backups = new List<ConfigBackupInfo>(files.Length);
        foreach (var file in files)
        {
            var info = new FileInfo(file);
            backups.Add(new ConfigBackupInfo(
                tier,
                info.FullName,
                info.Name,
                new DateTimeOffset(info.CreationTimeUtc, TimeSpan.Zero),
                info.Length));
        }

        return backups
            .OrderByDescending(b => b.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<ConfigDocument<T>> RollbackAsync<T>(
        ConfigTier tier,
        string backupFilePath,
        string? expectedCurrentHash = null,
        bool isLeadAdmin = true,
        string? operatorSam = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupFilePath);

        if (tier == ConfigTier.CoreSecurity && !isLeadAdmin)
        {
            throw new UnauthorizedAccessException("Only Lead Admins are authorized to roll back core-security.json.");
        }

        var fullBackupPath = PathSafetyValidator.EnsureSafeLocalPath(backupFilePath, _backupDirectory);
        if (!File.Exists(fullBackupPath))
        {
            throw new FileNotFoundException("Backup file was not found.", fullBackupPath);
        }

        var backupBytes = await File.ReadAllBytesAsync(fullBackupPath, cancellationToken).ConfigureAwait(false);
        var restoredModel = JsonSerializer.Deserialize<T>(backupBytes, WorkbenchJsonOptions.ConfigJsonOptions)
            ?? throw new InvalidDataException($"Backup file '{fullBackupPath}' deserialized to null.");

        var currentPath = GetConfigPath(tier);
        if (expectedCurrentHash is null && File.Exists(currentPath))
        {
            var currentBytes = await File.ReadAllBytesAsync(currentPath, cancellationToken).ConfigureAwait(false);
            expectedCurrentHash = ComputeSha256Hex(currentBytes);
        }

        return await SaveTierAsync(
            tier,
            restoredModel,
            expectedCurrentHash,
            WorkbenchEventIds.ConfigRollbackExecuted,
            AuditSeverity.Security,
            $"Rolled back {Path.GetFileName(currentPath)} from backup '{Path.GetFileName(fullBackupPath)}'.",
            operatorSam,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<ConfigDocument<T>> LoadTierAsync<T>(ConfigTier tier, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var filePath = PathSafetyValidator.EnsureSafeLocalPath(GetConfigPath(tier), _configDirectory);
        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException($"Configuration file '{filePath}' does not exist.", filePath);
            }

            var bytes = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
            var actualHash = ComputeSha256Hex(bytes);
            var sidecarPath = GetSidecarHashPath(filePath);
            string? expectedSidecarHash = null;
            var outOfBandEdit = false;

            if (File.Exists(sidecarPath))
            {
                expectedSidecarHash = (await File.ReadAllTextAsync(sidecarPath, cancellationToken).ConfigureAwait(false)).Trim();
                if (!string.IsNullOrEmpty(expectedSidecarHash) &&
                    !string.Equals(expectedSidecarHash, actualHash, StringComparison.OrdinalIgnoreCase))
                {
                    outOfBandEdit = true;
                    EmitOutOfBandEditEvent(tier, filePath, expectedSidecarHash, actualHash);
                }
            }

            var model = JsonSerializer.Deserialize<T>(bytes, WorkbenchJsonOptions.ConfigJsonOptions)
                ?? throw new InvalidDataException($"Configuration file '{filePath}' deserialized to null.");

            // Perform non-breaking in-memory Schema v1 -> v2 migration without modifying disk on read
            if (model is CoreSecurityConfig secCfg)
            {
                var migrated = ConfigSchemaMigrator.MigrateCoreSecurity(secCfg, out _);
                model = (T)(object)migrated;
            }
            else if (model is OperationalMappingsConfig opCfg)
            {
                var migrated = ConfigSchemaMigrator.MigrateOperationalMappings(opCfg, out _);
                model = (T)(object)migrated;
            }

            lock (_watcherStateLock)
            {
                _lastObservedHashes[tier] = actualHash;
            }

            return new ConfigDocument<T>(
                model,
                actualHash,
                filePath,
                outOfBandEdit,
                _timeProvider.GetUtcNow());
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task<ConfigDocument<T>> SaveTierAsync<T>(
        ConfigTier tier,
        T config,
        string? expectedHash,
        int auditEventId,
        AuditSeverity auditSeverity,
        string auditMessage,
        string? operatorSam,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var targetPath = PathSafetyValidator.EnsureSafeLocalPath(GetConfigPath(tier), _configDirectory);
        var sidecarPath = GetSidecarHashPath(targetPath);
        string? tempPath = null;

        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_configDirectory);
            Directory.CreateDirectory(_backupDirectory);

            var targetExists = File.Exists(targetPath);
            byte[]? existingBytes = null;
            string? currentDiskHash = null;

            if (targetExists)
            {
                existingBytes = await File.ReadAllBytesAsync(targetPath, cancellationToken).ConfigureAwait(false);
                currentDiskHash = ComputeSha256Hex(existingBytes);

                if (string.IsNullOrWhiteSpace(expectedHash) ||
                    !string.Equals(currentDiskHash, expectedHash.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new ConfigConcurrencyException(targetPath, expectedHash, currentDiskHash);
                }
            }

            // 1. Serialize & write to .tmp with Flush(flushToDisk: true)
            var serializedBytes = JsonSerializer.SerializeToUtf8Bytes(config, WorkbenchJsonOptions.ConfigJsonOptions);
            var newHash = ComputeSha256Hex(serializedBytes);

            tempPath = Path.Combine(_configDirectory, $"{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");
            await using (var tmpStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                await tmpStream.WriteAsync(serializedBytes, cancellationToken).ConfigureAwait(false);
                await tmpStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                tmpStream.Flush(flushToDisk: true);
            }

            // 2. Deserialize-verify the .tmp file before replacing the live config
            var tmpBytes = await File.ReadAllBytesAsync(tempPath, cancellationToken).ConfigureAwait(false);
            var verified = JsonSerializer.Deserialize<T>(tmpBytes, WorkbenchJsonOptions.ConfigJsonOptions);
            if (verified is null)
            {
                throw new InvalidDataException($"Temporary configuration file '{tempPath}' failed deserialization verification.");
            }

            // 3. Backup previous version (if one exists)
            if (targetExists && existingBytes is not null)
            {
                var seq = Interlocked.Increment(ref _backupSequence);
                var timestamp = _timeProvider.GetUtcNow().ToString("yyyyMMddTHHmmssfffZ");
                var backupName = $"{GetBackupStem(tier)}.{timestamp}.{seq:D6}.json";
                var backupPath = Path.Combine(_backupDirectory, backupName);
                await File.WriteAllBytesAsync(backupPath, existingBytes, cancellationToken).ConfigureAwait(false);
            }

            // 4. Atomically replace target + update sidecar hash
            lock (_watcherStateLock)
            {
                _internalSavesInFlight.Add(tier);
                _lastObservedHashes[tier] = newHash;
            }

            try
            {
                if (targetExists)
                {
                    File.Replace(tempPath, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tempPath, targetPath);
                }
                tempPath = null;

                await WriteSidecarHashAtomicallyAsync(sidecarPath, newHash, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                lock (_watcherStateLock)
                {
                    _internalSavesInFlight.Remove(tier);
                }
            }

            // 5. Rotate backups (retain newest _maxBackupRevisions)
            RotateBackups(tier);

            // 6. Emit audit log event
            _auditLogger?.Log(new AuditEvent
            {
                TimestampUtc = _timeProvider.GetUtcNow(),
                EventId = auditEventId,
                Severity = auditSeverity,
                Category = "ConfigManagement",
                Message = auditMessage,
                OperatorSam = string.IsNullOrWhiteSpace(operatorSam) ? string.Empty : operatorSam,
                Target = targetPath,
                Outcome = "success",
                Details = new Dictionary<string, object?>
                {
                    ["tier"] = tier.ToString(),
                    ["previous_sha256"] = currentDiskHash,
                    ["new_sha256"] = newHash
                }
            });

            return new ConfigDocument<T>(
                verified,
                newHash,
                targetPath,
                OutOfBandEditDetected: false,
                _timeProvider.GetUtcNow());
        }
        finally
        {
            if (tempPath is not null && File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of abandoned temp file
                }
            }

            _ioLock.Release();
        }
    }

    private async Task WriteSidecarHashAtomicallyAsync(string sidecarPath, string hash, CancellationToken cancellationToken)
    {
        var tmpSidecar = $"{sidecarPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            var hashBytes = Encoding.UTF8.GetBytes(hash + Environment.NewLine);
            await File.WriteAllBytesAsync(tmpSidecar, hashBytes, cancellationToken).ConfigureAwait(false);
            File.Move(tmpSidecar, sidecarPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpSidecar))
            {
                try
                {
                    File.Delete(tmpSidecar);
                }
                catch
                {
                    // Best-effort cleanup
                }
            }
        }
    }

    private void RotateBackups(ConfigTier tier)
    {
        var stem = GetBackupStem(tier);
        var files = Directory.GetFiles(_backupDirectory, $"{stem}.*.json", SearchOption.TopDirectoryOnly)
            .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        for (var i = _maxBackupRevisions; i < files.Count; i++)
        {
            try
            {
                File.Delete(files[i]);
            }
            catch
            {
                // Best-effort rotation cleanup
            }
        }
    }

    private void OnWatcherEvent(object sender, FileSystemEventArgs e)
    {
        HandleWatcherPath(e.FullPath);
    }

    private void OnWatcherRenamed(object sender, RenamedEventArgs e)
    {
        HandleWatcherPath(e.FullPath);
    }

    private void HandleWatcherPath(string fullPath)
    {
        if (_disposed)
        {
            return;
        }

        ConfigTier tier;
        var fileName = Path.GetFileName(fullPath);
        if (string.Equals(fileName, CoreSecurityFileName, StringComparison.OrdinalIgnoreCase))
        {
            tier = ConfigTier.CoreSecurity;
        }
        else if (string.Equals(fileName, OperationalMappingsFileName, StringComparison.OrdinalIgnoreCase))
        {
            tier = ConfigTier.OperationalMappings;
        }
        else
        {
            return;
        }

        lock (_watcherStateLock)
        {
            if (_internalSavesInFlight.Contains(tier))
            {
                return;
            }
        }

        byte[]? bytes = null;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (!File.Exists(fullPath))
                {
                    return;
                }

                bytes = File.ReadAllBytes(fullPath);
                break;
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(15);
            }
            catch
            {
                return;
            }
        }

        if (bytes is null)
        {
            return;
        }

        var liveHash = ComputeSha256Hex(bytes);
        var sidecarPath = GetSidecarHashPath(fullPath);
        string? sidecarHash = null;
        var outOfBand = false;

        try
        {
            if (File.Exists(sidecarPath))
            {
                sidecarHash = File.ReadAllText(sidecarPath).Trim();
                if (!string.IsNullOrEmpty(sidecarHash) &&
                    !string.Equals(sidecarHash, liveHash, StringComparison.OrdinalIgnoreCase))
                {
                    outOfBand = true;
                }
            }
        }
        catch
        {
            // Ignore transient sidecar read errors
        }

        lock (_watcherStateLock)
        {
            if (_internalSavesInFlight.Contains(tier))
            {
                return;
            }

            if (_lastObservedHashes.TryGetValue(tier, out var previousHash) &&
                string.Equals(previousHash, liveHash, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _lastObservedHashes[tier] = liveHash;
        }

        if (outOfBand)
        {
            EmitOutOfBandEditEvent(tier, fullPath, sidecarHash, liveHash);
        }

        ConfigChanged?.Invoke(this, new ConfigChangedEventArgs(tier, fullPath, liveHash, outOfBand));
    }

    private void EmitOutOfBandEditEvent(ConfigTier tier, string filePath, string? expectedSidecarHash, string actualHash)
    {
        _auditLogger?.Log(new AuditEvent
        {
            TimestampUtc = _timeProvider.GetUtcNow(),
            EventId = WorkbenchEventIds.ConfigOutOfBandEditDetected,
            Severity = AuditSeverity.Critical,
            Category = "ConfigIntegrity",
            Message = $"Out-of-band edit detected on '{Path.GetFileName(filePath)}': SHA-256 hash mismatch against saved sidecar.",
            Target = filePath,
            Outcome = "tamper_or_external_edit_detected",
            Details = new Dictionary<string, object?>
            {
                ["tier"] = tier.ToString(),
                ["expected_sha256"] = expectedSidecarHash,
                ["actual_sha256"] = actualHash
            }
        });
    }

    private static string GetBackupStem(ConfigTier tier) => tier switch
    {
        ConfigTier.CoreSecurity => "core-security",
        ConfigTier.OperationalMappings => "operational-mappings",
        _ => throw new ArgumentOutOfRangeException(nameof(tier))
    };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Changed -= OnWatcherEvent;
            _watcher.Created -= OnWatcherEvent;
            _watcher.Renamed -= OnWatcherRenamed;
            _watcher.Dispose();
        }

        _ioLock.Dispose();
    }
}
