using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZSets.App.ViewModels;

/// <summary>The app's colour theme.</summary>
public enum AppTheme
{
    /// <summary>Follow Windows.</summary>
    System,

    /// <summary>Always light.</summary>
    Light,

    /// <summary>Always dark.</summary>
    Dark,
}

/// <summary>Per-user app settings (the service keeps its own).</summary>
public sealed record AppSettings
{
    /// <summary>Colour theme.</summary>
    public AppTheme Theme { get; set; } = AppTheme.System;
}

/// <summary>Reads and writes <see cref="AppSettings"/> as JSON in a folder (<c>%LocalAppData%\zSets</c> in the app).</summary>
/// <param name="folder">The folder.</param>
public sealed class AppSettingsStore(string folder)
{
    /// <summary>The file name in the folder.</summary>
    public const string FileName = "app-settings.json";

    private string Path => System.IO.Path.Combine(folder, FileName);

    /// <summary>Reads the settings; a missing or broken file gives the defaults.</summary>
    /// <returns>The settings.</returns>
    public AppSettings Load()
    {
        try
        {
            return File.Exists(Path) ? JsonSerializer.Deserialize(File.ReadAllText(Path), AppSettingsJson.Default.AppSettings) ?? new() : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    /// <summary>Writes the settings atomically. A failure (file locked, folder not writable) keeps the old file.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>Whether the file was written.</returns>
    public bool Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var temp = Path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, AppSettingsJson.Default.AppSettings));
            File.Move(temp, Path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppSettingsJson : JsonSerializerContext;
