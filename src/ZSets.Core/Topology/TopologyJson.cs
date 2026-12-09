using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZSets.Core.Topology;

/// <summary>Reads and writes <see cref="TopologySnapshot"/> as JSON (the fixture and <c>--json</c> format).</summary>
public static class TopologyJson
{
    /// <summary>Serializes a snapshot to indented JSON.</summary>
    /// <param name="snapshot">The snapshot.</param>
    /// <returns>JSON text.</returns>
    public static string Serialize(TopologySnapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, TopologyJsonContext.Default.TopologySnapshot);

    /// <summary>Parses a snapshot from JSON.</summary>
    /// <param name="json">JSON text.</param>
    /// <returns>The snapshot.</returns>
    /// <exception cref="TopologyException">The text is not a valid snapshot.</exception>
    public static TopologySnapshot Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, TopologyJsonContext.Default.TopologySnapshot)
                ?? throw new TopologyException("The JSON document is empty.");
        }
        catch (JsonException ex)
        {
            throw new TopologyException($"Invalid topology JSON: {ex.Message}", ex);
        }
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UseStringEnumConverter = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(TopologySnapshot))]
internal sealed partial class TopologyJsonContext : JsonSerializerContext;
