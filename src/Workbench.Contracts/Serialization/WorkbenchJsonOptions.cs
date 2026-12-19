using System.Text.Json;
using System.Text.Json.Serialization;

namespace Workbench.Contracts.Serialization;

/// <summary>
/// Centralized <see cref="JsonSerializerOptions"/> configurations for audit logs and configuration files.
/// </summary>
public static class WorkbenchJsonOptions
{
    /// <summary>
    /// Strict single-line snake_case JSON options for VMware Aria Operations for Logs JSONL output.
    /// </summary>
    public static JsonSerializerOptions AuditJsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = null,
        WriteIndented = false,
        MaxDepth = 32,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)
        }
    };

    /// <summary>
    /// Indented camelCase JSON options for human-editable two-tier configuration files.
    /// </summary>
    public static JsonSerializerOptions ConfigJsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        MaxDepth = 32,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters =
        {
            new JsonStringEnumConverter()
        }
    };
}
