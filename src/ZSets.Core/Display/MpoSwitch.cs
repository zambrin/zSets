using System.Text.Json;
using System.Text.Json.Serialization;
using ZSets.Core.Applying;

namespace ZSets.Core.Display;

/// <summary>
/// The MPO values as they were before zSets first changed them. Saved once, before the first write, and kept until
/// <see cref="MpoSwitch.Undo"/> puts them back. Unlike the session journal it survives game sessions: the MPO switch
/// is a system setting (ADR-0018).
/// </summary>
public sealed record MpoBackup
{
    /// <summary>The schema version this build writes and understands.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Format version of the document.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>When the backup was taken.</summary>
    public DateTimeOffset SavedAtUtc { get; set; }

    /// <summary>Data of each value before zSets (null = absent).</summary>
    public Dictionary<MpoValue, uint?> Values { get; set; } = [];
}

/// <summary>Where the <see cref="MpoBackup"/> lives.</summary>
public interface IMpoBackupStore
{
    /// <summary>Reads the backup.</summary>
    /// <returns>The backup, or null.</returns>
    MpoBackup? Load();

    /// <summary>Stores the backup durably.</summary>
    /// <param name="backup">The backup.</param>
    void Save(MpoBackup backup);

    /// <summary>Removes it.</summary>
    void Delete();
}

/// <summary>Stores the backup in one JSON file, replaced atomically.</summary>
/// <param name="path">File path.</param>
public sealed class FileMpoBackupStore(string path) : IMpoBackupStore
{
    /// <summary>The file path.</summary>
    public string Path { get; } = System.IO.Path.GetFullPath(path);

    /// <inheritdoc />
    public MpoBackup? Load()
    {
        if (!File.Exists(Path))
        {
            return null;
        }

        try
        {
            var backup = JsonSerializer.Deserialize(File.ReadAllText(Path), MpoJsonContext.Default.MpoBackup);
            return backup is { SchemaVersion: MpoBackup.CurrentSchemaVersion }
                ? backup
                : throw new JournalException($"{Path} has an unknown format.");
        }
        catch (JsonException ex)
        {
            throw new JournalException($"Invalid MPO backup JSON in {Path}: {ex.Message}", ex);
        }
    }

    /// <inheritdoc />
    public void Save(MpoBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(JsonSerializer.Serialize(backup, MpoJsonContext.Default.MpoBackup));
            writer.WriteLine();
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, Path, overwrite: true);
    }

    /// <inheritdoc />
    public void Delete() => File.Delete(Path);
}

/// <summary>An in-memory store, for tests.</summary>
public sealed class MemoryMpoBackupStore : IMpoBackupStore
{
    /// <summary>The stored backup.</summary>
    public MpoBackup? Current { get; private set; }

    /// <inheritdoc />
    public MpoBackup? Load() => Current;

    /// <inheritdoc />
    public void Save(MpoBackup backup) => Current = backup;

    /// <inheritdoc />
    public void Delete() => Current = null;
}

/// <summary>One value the switch wrote or deleted.</summary>
/// <param name="Value">The value.</param>
/// <param name="Before">Data before (null = absent).</param>
/// <param name="After">Data wanted (null = deleted).</param>
/// <param name="Result">What Windows answered.</param>
public sealed record MpoChange(MpoValue Value, uint? Before, uint? After, ControlResult Result);

/// <summary>Outcome of a switch or an undo.</summary>
/// <param name="Changes">Values that differed and were written, in order.</param>
/// <param name="BackupTaken">True when this call saved the backup.</param>
public sealed record MpoSwitchReport(IReadOnlyList<MpoChange> Changes, bool BackupTaken)
{
    /// <summary>True when every write succeeded.</summary>
    public bool AllOk => Changes.All(c => c.Result.IsOk);
}

/// <summary>
/// Sets the MPO values to a mode, saving the values it found before the first change so <see cref="Undo"/> can put
/// them back. Only values that differ are written. Nothing takes effect until the display driver and DWM restart.
/// </summary>
/// <param name="registry">Registry access.</param>
/// <param name="backups">Backup store.</param>
/// <param name="time">Clock.</param>
public sealed class MpoSwitch(IMpoRegistry registry, IMpoBackupStore backups, TimeProvider time)
{
    /// <summary>Reads all values.</summary>
    /// <returns>Data per value (null = absent), or the first failure.</returns>
    public ControlResult<IReadOnlyDictionary<MpoValue, uint?>> ReadAll()
    {
        var values = new Dictionary<MpoValue, uint?>();
        foreach (var value in MpoSettings.All)
        {
            var read = registry.Read(value);
            if (!read.IsOk)
            {
                return new(read.Status, null, read.ErrorCode);
            }

            values[value] = read.Value;
        }

        return new(ControlStatus.Ok, values);
    }

    /// <summary>Sets the values for a mode.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>What changed. A failed read returns no changes and a failed result in the first entry.</returns>
    public MpoSwitchReport Set(MpoMode mode) => Write(MpoSettings.Target(mode), takeBackup: true);

    /// <summary>Puts back the values saved before zSets' first change, then forgets the backup.</summary>
    /// <returns>What changed, or null when there is no backup.</returns>
    public MpoSwitchReport? Undo()
    {
        var backup = backups.Load();
        if (backup is null)
        {
            return null;
        }

        var wanted = MpoSettings.All.ToDictionary(v => v, v => backup.Values.TryGetValue(v, out var d) ? d : null);
        var report = Write(wanted, takeBackup: false);
        if (report.AllOk)
        {
            backups.Delete();
        }

        return report;
    }

    private MpoSwitchReport Write(IReadOnlyDictionary<MpoValue, uint?> wanted, bool takeBackup)
    {
        var current = ReadAll();
        if (!current.IsOk)
        {
            return new([new MpoChange(MpoSettings.All[0], null, null, current.WithoutValue)], false);
        }

        var differing = MpoSettings.All.Where(v => current.Value![v] != wanted[v]).ToList();
        var backupTaken = false;
        if (takeBackup && differing.Count > 0 && backups.Load() is null)
        {
            backups.Save(new MpoBackup { SavedAtUtc = time.GetUtcNow(), Values = new Dictionary<MpoValue, uint?>(current.Value!) });
            backupTaken = true;
        }

        var changes = new List<MpoChange>();
        foreach (var value in differing)
        {
            var after = wanted[value];
            var result = after is { } data ? registry.Write(value, data) : registry.Delete(value);
            changes.Add(new MpoChange(value, current.Value![value], after, result));
        }

        return new(changes, backupTaken);
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UseStringEnumConverter = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(MpoBackup))]
internal sealed partial class MpoJsonContext : JsonSerializerContext;
