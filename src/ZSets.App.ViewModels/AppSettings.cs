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

    /// <summary>Notify when a game is optimized and when it ends (problems are always shown).</summary>
    public bool Notifications { get; set; } = true;

    /// <summary>Show a badge on the taskbar button while a game is optimized.</summary>
    public bool TaskbarBadge { get; set; } = true;

    /// <summary>The first-run question about starting with Windows was answered.</summary>
    public bool StartupAsked { get; set; }

    /// <summary>The "still running in the tray" notification was shown once.</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>Profiles of the games optimized most recently, newest first (the jump list).</summary>
    public IReadOnlyList<string> RecentGames { get; set; } = [];

    /// <inheritdoc />
    public bool Equals(AppSettings? other) =>
        other is not null && Theme == other.Theme && Notifications == other.Notifications && TaskbarBadge == other.TaskbarBadge &&
        StartupAsked == other.StartupAsked && TrayHintShown == other.TrayHintShown && RecentGames.SequenceEqual(other.RecentGames);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Theme, Notifications, TaskbarBadge, StartupAsked, TrayHintShown, RecentGames.Count);
}

/// <summary>
/// Reads and writes <see cref="AppSettings"/> as JSON in a folder (<c>%LocalAppData%\zSets</c> in the app). One store is
/// shared by the view models: <see cref="Update"/> builds on <see cref="Current"/>, so no one saves a stale copy.
/// </summary>
/// <param name="folder">The folder.</param>
public sealed class AppSettingsStore(string folder)
{
    /// <summary>The file name in the folder.</summary>
    public const string FileName = "app-settings.json";

    private AppSettings? _current;

    /// <summary>Raised (on the caller's thread) after <see cref="Update"/> changed the settings.</summary>
    public event EventHandler? Changed;

    /// <summary>The settings in use: read from the file once, then kept in memory.</summary>
    public AppSettings Current => _current ??= Load();

    private string Path => System.IO.Path.Combine(folder, FileName);

    /// <summary>Changes the settings and saves them. A change that cannot be saved still holds until the app ends.</summary>
    /// <param name="change">Makes the new settings from the current ones.</param>
    /// <returns>False when the file could not be written.</returns>
    public bool Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var next = change(Current);
        if (next.Equals(Current))
        {
            return true;
        }

        _current = next;
        var saved = Save(next);
        Changed?.Invoke(this, EventArgs.Empty);
        return saved;
    }

    /// <summary>Reads the settings; a missing or broken file gives the defaults.</summary>
    /// <returns>The settings.</returns>
    public AppSettings Load()
    {
        try
        {
            var settings = File.Exists(Path) ? JsonSerializer.Deserialize(File.ReadAllText(Path), AppSettingsJson.Default.AppSettings) ?? new() : new();

            // A hand-edited "RecentGames": null must not break the jump list.
            return settings.RecentGames is null ? settings with { RecentGames = [] } : settings;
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
