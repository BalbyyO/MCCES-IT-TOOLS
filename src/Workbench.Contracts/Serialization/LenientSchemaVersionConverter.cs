using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Workbench.Contracts.Serialization;

/// <summary>
/// Deserializes <c>schemaVersion</c> leniently from string (<c>"1.0"</c>, <c>"2.0"</c>, <c>"2"</c>)
/// or integer (<c>1</c>, <c>2</c>) JSON tokens while serializing canonically as <c>"2.0"</c>.
/// </summary>
public sealed class LenientSchemaVersionConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString()?.Trim() ?? "1.0",
            JsonTokenType.Number => reader.TryGetInt32(out var intVal)
                ? intVal.ToString(CultureInfo.InvariantCulture)
                : reader.GetDouble().ToString(CultureInfo.InvariantCulture),
            _ => throw new JsonException($"Unexpected token '{reader.TokenType}' for schemaVersion.")
        };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        => writer.WriteStringValue(string.IsNullOrWhiteSpace(value) ? "2.0" : value);
}
