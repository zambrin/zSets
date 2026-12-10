using System.Text.Json;
using System.Text.Json.Serialization;
using ZSets.Core.Policies;

namespace ZSets.Core.Watching;

/// <summary>
/// Settings of the zSets service, kept in <c>%ProgramData%\zSets\service.json</c>. Changed through
/// <c>zsets service use</c>, <c>pause</c> and <c>resume</c> (later the tray app), never by hand while the service runs.
/// </summary>
public sealed record ServiceConfig
{
    /// <summary>The schema version this build writes and understands.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Format version of the document.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>
    /// Enabled profiles in priority order: shipped profile names, or names of files in
    /// <c>%ProgramData%\zSets\profiles</c> (without <c>.json</c>).
    /// </summary>
    public IReadOnlyList<string> Profiles { get; set; } = [];

    /// <summary>True when the user paused automatic applying.</summary>
    public bool Paused { get; set; }
}

/// <summary>Reads and writes <see cref="ServiceConfig"/>.</summary>
public static class ServiceConfigJson
{
    /// <summary>Serializes the settings to indented JSON.</summary>
    /// <param name="config">The settings.</param>
    /// <returns>JSON text.</returns>
    public static string Serialize(ServiceConfig config) =>
        JsonSerializer.Serialize(config, ServiceConfigJsonContext.Default.ServiceConfig);

    /// <summary>Parses the settings.</summary>
    /// <param name="json">JSON text.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="PolicyException">The text is not valid.</exception>
    public static ServiceConfig Deserialize(string json)
    {
        ServiceConfig config;
        try
        {
            config = JsonSerializer.Deserialize(json, ServiceConfigJsonContext.Default.ServiceConfig)
                ?? throw new PolicyException("The service settings document is empty.");
        }
        catch (JsonException ex)
        {
            throw new PolicyException($"Invalid service settings JSON: {ex.Message}", ex);
        }

        if (config.SchemaVersion != ServiceConfig.CurrentSchemaVersion)
        {
            throw new PolicyException($"Service settings schema {config.SchemaVersion} is not supported (expected {ServiceConfig.CurrentSchemaVersion}).");
        }

        return config;
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ServiceConfig))]
internal sealed partial class ServiceConfigJsonContext : JsonSerializerContext;
