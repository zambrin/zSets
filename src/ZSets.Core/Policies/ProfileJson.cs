using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZSets.Core.Policies;

/// <summary>Reads and writes <see cref="Profile"/> as JSON. Unknown properties are errors, so typos do not pass silently.</summary>
public static class ProfileJson
{
    /// <summary>Serializes a profile to indented JSON.</summary>
    /// <param name="profile">The profile.</param>
    /// <returns>JSON text.</returns>
    public static string Serialize(Profile profile) =>
        JsonSerializer.Serialize(profile, ProfileJsonContext.Default.Profile);

    /// <summary>Parses and validates a profile.</summary>
    /// <param name="json">JSON text.</param>
    /// <returns>The profile.</returns>
    /// <exception cref="PolicyException">The text is not a valid profile.</exception>
    public static Profile Deserialize(string json)
    {
        Profile profile;
        try
        {
            profile = JsonSerializer.Deserialize(json, ProfileJsonContext.Default.Profile)
                ?? throw new PolicyException("The profile JSON document is empty.");
        }
        catch (JsonException ex)
        {
            throw new PolicyException($"Invalid profile JSON: {ex.Message}", ex);
        }

        ProfileValidator.Validate(profile);
        return profile;
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UseStringEnumConverter = true,
    RespectNullableAnnotations = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(Profile))]
internal sealed partial class ProfileJsonContext : JsonSerializerContext;
