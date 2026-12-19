using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Workbench.Core.Logging;

/// <summary>
/// Recursively redacts configured secret keys and 48-digit BitLocker recovery keys from audit payloads.
/// </summary>
public sealed partial class SecretRedactor
{
    public const string RedactedValue = "[REDACTED]";
    public const string RedactedBitLockerValue = "[REDACTED_BITLOCKER_KEY]";

    private static readonly string[] DefaultSecretKeys =
    [
        "password",
        "authorization",
        "recoveryPassword",
        "msFVE-RecoveryPassword",
        "msLAPS-Password",
        "msLAPS-EncryptedPassword",
        "msLAPS-EncryptedPasswordHistory",
        "ms-Mcs-AdmPwd",
        "lapsPasswordHistory",
        "pin",
        "newPin",
        "temporaryPin",
        "bitlockerPin",
        "secret",
        "token"
    ];

    private static readonly string[] SensitiveKeySubstrings =
    [
        "password",
        "secret",
        "token",
        "authorization",
        "bitlockerpin",
        "temporarypin",
        "newpin"
    ];

    private readonly HashSet<string> _redactedKeys;

    public SecretRedactor(IEnumerable<string>? configuredKeys = null)
    {
        _redactedKeys = new HashSet<string>(DefaultSecretKeys, StringComparer.OrdinalIgnoreCase);
        if (configuredKeys is not null)
        {
            foreach (var key in configuredKeys)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    _redactedKeys.Add(key.Trim());
                }
            }
        }
    }

    [GeneratedRegex(@"\b\d{6}(-\d{6}){7}\b", RegexOptions.CultureInvariant)]
    private static partial Regex BitLockerRecoveryKeyRegex();

    public bool IsSecretKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        if (_redactedKeys.Contains(key))
        {
            return true;
        }

        foreach (var substring in SensitiveKeySubstrings)
        {
            if (key.Contains(substring, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public string RedactString(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        return BitLockerRecoveryKeyRegex().Replace(input, RedactedBitLockerValue);
    }

    public IReadOnlyDictionary<string, object?>? RedactDictionary(IReadOnlyDictionary<string, object?>? source)
    {
        if (source is null)
        {
            return null;
        }

        var result = new Dictionary<string, object?>(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            result[key] = IsSecretKey(key) ? RedactedValue : RedactValue(value);
        }

        return result;
    }

    public object? RedactValue(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case string str:
                return RedactString(str);
            case JsonElement element:
                return RedactJsonElement(element);
            case JsonNode node:
                return RedactJsonNode(node);
            case IDictionary dict:
                return RedactNonGenericDictionary(dict);
            case IReadOnlyDictionary<string, object?> roDict:
                return RedactDictionary(roDict);
            case IReadOnlyDictionary<string, string> strDict:
                return RedactStringDictionary(strDict);
            case IEnumerable enumerable:
                return RedactEnumerable(enumerable);
        }

        var type = value.GetType();
        if (type.IsPrimitive || value is decimal or DateTime or DateTimeOffset or TimeSpan or TimeOnly or DateOnly or Guid || type.IsEnum)
        {
            return value;
        }

        return RedactObjectProperties(value, type);
    }

    private Dictionary<string, object?> RedactStringDictionary(IReadOnlyDictionary<string, string> source)
    {
        var result = new Dictionary<string, object?>(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, val) in source)
        {
            result[key] = IsSecretKey(key) ? RedactedValue : RedactString(val);
        }

        return result;
    }

    private Dictionary<string, object?> RedactNonGenericDictionary(IDictionary source)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in source)
        {
            var key = entry.Key?.ToString() ?? string.Empty;
            result[key] = IsSecretKey(key) ? RedactedValue : RedactValue(entry.Value);
        }

        return result;
    }

    private List<object?> RedactEnumerable(IEnumerable enumerable)
    {
        var list = new List<object?>();
        foreach (var item in enumerable)
        {
            list.Add(RedactValue(item));
        }

        return list;
    }

    private object? RedactJsonElement(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Object => RedactJsonObjectElement(element),
            JsonValueKind.Array => element.EnumerateArray().Select(RedactJsonElement).ToList(),
            JsonValueKind.String => RedactString(element.GetString() ?? string.Empty),
            JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.TryGetDouble(out var d) ? d : element.GetRawText(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private Dictionary<string, object?> RedactJsonObjectElement(JsonElement obj)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in obj.EnumerateObject())
        {
            result[prop.Name] = IsSecretKey(prop.Name) ? RedactedValue : RedactJsonElement(prop.Value);
        }

        return result;
    }

    private object? RedactJsonNode(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in obj)
                {
                    dict[kvp.Key] = IsSecretKey(kvp.Key)
                        ? RedactedValue
                        : (kvp.Value is null ? null : RedactJsonNode(kvp.Value));
                }
                return dict;
            case JsonArray arr:
                return arr.Select(item => item is null ? null : RedactJsonNode(item)).ToList();
            case JsonValue val:
                if (val.TryGetValue<string>(out var str))
                {
                    return RedactString(str);
                }
                if (val.TryGetValue<long>(out var l))
                {
                    return l;
                }
                if (val.TryGetValue<double>(out var d))
                {
                    return d;
                }
                if (val.TryGetValue<bool>(out var b))
                {
                    return b;
                }
                return val.ToJsonString();
            default:
                return null;
        }
    }

    private Dictionary<string, object?> RedactObjectProperties(object instance, Type type)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            if (IsSecretKey(prop.Name))
            {
                result[prop.Name] = RedactedValue;
                continue;
            }

            object? propVal;
            try
            {
                propVal = prop.GetValue(instance);
            }
            catch
            {
                propVal = null;
            }

            result[prop.Name] = RedactValue(propVal);
        }

        return result;
    }
}
