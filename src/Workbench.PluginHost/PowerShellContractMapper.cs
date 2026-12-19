using System.Collections;
using System.Globalization;
using System.Management.Automation;
using Workbench.Contracts;
using Workbench.Contracts.Models;

namespace Workbench.PluginHost;

internal static class PowerShellContractMapper
{
    public static PluginManifest MapManifest(PSObject? psObject, string modulePath, string? manifestPath)
    {
        if (psObject?.BaseObject is PluginManifest direct)
        {
            return direct with
            {
                ModulePath = modulePath,
                ManifestPath = manifestPath ?? direct.ManifestPath
            };
        }

        var map = ToDictionary(psObject);
        var fallbackId = Path.GetFileNameWithoutExtension(modulePath);

        return new PluginManifest
        {
            Id = GetString(map, "Id", fallbackId),
            Name = GetString(map, "Name", fallbackId),
            Version = GetString(map, "Version", "2.0.1"),
            Description = GetString(map, "Description", string.Empty),
            Author = GetString(map, "Author", string.Empty),
            Category = GetString(map, "Category", "General"),
            ModulePath = modulePath,
            ManifestPath = manifestPath,
            RequiresElevation = GetBool(map, "RequiresElevation", false),
            RequiredRoles = GetStringList(map, "RequiredRoles"),
            SupportedActions = GetStringList(map, "SupportedActions"),
            Capabilities = GetStringList(map, "Capabilities")
        };
    }

    public static PluginStepResult MapStepResult(PSObject? psObject, string defaultPluginId, string defaultStepName)
    {
        if (psObject?.BaseObject is PluginStepResult direct)
        {
            return direct;
        }

        var map = ToDictionary(psObject);
        var success = GetBool(map, "Success", true);
        var defaultStatus = success ? "Completed" : "Failed";
        var defaultEventId = success ? WorkbenchEventIds.PluginStepSucceeded : WorkbenchEventIds.PluginStepFailed;
        var defaultSeverity = success ? AuditSeverity.Info : AuditSeverity.Error;

        return new PluginStepResult
        {
            PluginId = GetString(map, "PluginId", defaultPluginId),
            StepName = GetString(map, "StepName", defaultStepName),
            Success = success,
            Status = GetString(map, "Status", defaultStatus),
            EventId = GetInt(map, "EventId", defaultEventId),
            Severity = GetSeverity(map, defaultSeverity),
            Message = GetString(map, "Message", string.Empty),
            Target = GetNullableString(map, "Target"),
            Duration = GetTimeSpan(map, "Duration"),
            Details = GetObjectDictionary(map, "Details") ?? new Dictionary<string, object?>(),
            BeforeState = GetObjectDictionary(map, "BeforeState"),
            AfterState = GetObjectDictionary(map, "AfterState"),
            TechnicalError = GetNullableString(map, "TechnicalError"),
            TransientSecrets = GetStringDictionary(map, "TransientSecrets")
        };
    }

    private static Dictionary<string, object?> ToDictionary(PSObject? psObject)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (psObject is null)
        {
            return result;
        }

        if (psObject.BaseObject is IDictionary dict)
        {
            foreach (DictionaryEntry entry in dict)
            {
                var key = entry.Key?.ToString();
                if (!string.IsNullOrWhiteSpace(key))
                {
                    result[key] = Unwrap(entry.Value);
                }
            }

            return result;
        }

        foreach (var prop in psObject.Properties)
        {
            if (prop.IsGettable)
            {
                result[prop.Name] = Unwrap(prop.Value);
            }
        }

        return result;
    }

    private static object? Unwrap(object? value)
    {
        if (value is PSObject psObj)
        {
            return Unwrap(psObj.BaseObject);
        }

        if (value is IDictionary dict)
        {
            var converted = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in dict)
            {
                var key = entry.Key?.ToString();
                if (!string.IsNullOrWhiteSpace(key))
                {
                    converted[key] = Unwrap(entry.Value);
                }
            }

            return converted;
        }

        if (value is IEnumerable enumerable and not string)
        {
            var list = new List<object?>();
            foreach (var item in enumerable)
            {
                list.Add(Unwrap(item));
            }

            return list;
        }

        return value;
    }

    private static string GetString(IReadOnlyDictionary<string, object?> map, string key, string fallback)
        => map.TryGetValue(key, out var val) && val is not null && !string.IsNullOrWhiteSpace(val.ToString())
            ? val.ToString()!
            : fallback;

    private static string? GetNullableString(IReadOnlyDictionary<string, object?> map, string key)
        => map.TryGetValue(key, out var val) && val is not null ? val.ToString() : null;

    private static bool GetBool(IReadOnlyDictionary<string, object?> map, string key, bool fallback)
    {
        if (!map.TryGetValue(key, out var val) || val is null)
        {
            return fallback;
        }

        if (val is bool b)
        {
            return b;
        }

        return bool.TryParse(val.ToString(), out var parsed) ? parsed : fallback;
    }

    private static int GetInt(IReadOnlyDictionary<string, object?> map, string key, int fallback)
    {
        if (!map.TryGetValue(key, out var val) || val is null)
        {
            return fallback;
        }

        if (val is int i)
        {
            return i;
        }

        return int.TryParse(val.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private static AuditSeverity GetSeverity(IReadOnlyDictionary<string, object?> map, AuditSeverity fallback)
    {
        if (!map.TryGetValue(key: "Severity", out var val) || val is null)
        {
            return fallback;
        }

        if (val is AuditSeverity sev)
        {
            return sev;
        }

        if (val is int num && Enum.IsDefined(typeof(AuditSeverity), num))
        {
            return (AuditSeverity)num;
        }

        return Enum.TryParse<AuditSeverity>(val.ToString(), ignoreCase: true, out var parsed)
            ? parsed
            : fallback;
    }

    private static TimeSpan GetTimeSpan(IReadOnlyDictionary<string, object?> map, string key)
    {
        if (!map.TryGetValue(key, out var val) || val is null)
        {
            return TimeSpan.Zero;
        }

        return val switch
        {
            TimeSpan ts => ts,
            double d => TimeSpan.FromMilliseconds(d),
            int i => TimeSpan.FromMilliseconds(i),
            long l => TimeSpan.FromMilliseconds(l),
            string s when TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => TimeSpan.Zero
        };
    }

    private static IReadOnlyList<string> GetStringList(IReadOnlyDictionary<string, object?> map, string key)
    {
        if (!map.TryGetValue(key, out var val) || val is null)
        {
            return [];
        }

        if (val is string s)
        {
            return string.IsNullOrWhiteSpace(s) ? [] : [s];
        }

        if (val is IEnumerable enumerable)
        {
            var list = new List<string>();
            foreach (var item in enumerable)
            {
                var str = item?.ToString();
                if (!string.IsNullOrWhiteSpace(str))
                {
                    list.Add(str);
                }
            }

            return list;
        }

        return [];
    }

    private static IReadOnlyDictionary<string, object?>? GetObjectDictionary(IReadOnlyDictionary<string, object?> map, string key)
    {
        if (!map.TryGetValue(key, out var val) || val is not IReadOnlyDictionary<string, object?> dict)
        {
            return null;
        }

        return dict;
    }

    private static IReadOnlyDictionary<string, string>? GetStringDictionary(IReadOnlyDictionary<string, object?> map, string key)
    {
        if (!map.TryGetValue(key, out var val) || val is null)
        {
            return null;
        }

        if (val is IReadOnlyDictionary<string, object?> objDict)
        {
            var converted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in objDict)
            {
                if (v is not null)
                {
                    converted[k] = v.ToString() ?? string.Empty;
                }
            }

            return converted;
        }

        return null;
    }
}
