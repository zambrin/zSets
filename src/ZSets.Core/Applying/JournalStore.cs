namespace ZSets.Core.Applying;

/// <summary>Where the <see cref="Journal"/> lives.</summary>
public interface IJournalStore
{
    /// <summary>Reads the journal.</summary>
    /// <returns>The journal, or null when there is none.</returns>
    /// <exception cref="JournalException">The stored journal cannot be read.</exception>
    Journal? Load();

    /// <summary>Replaces the stored journal. Must be durable when it returns.</summary>
    /// <param name="journal">The journal.</param>
    void Save(Journal journal);

    /// <summary>Removes the stored journal, if any.</summary>
    void Delete();
}

/// <summary>
/// Stores the journal in one JSON file. Each save writes a temporary file, flushes it to disk and renames it over the
/// old one, so a crash leaves either the old or the new journal, never half of one.
/// </summary>
/// <param name="path">Journal file path; its folder is created when needed.</param>
public sealed class FileJournalStore(string path) : IJournalStore
{
    /// <summary>The journal file path.</summary>
    public string Path { get; } = System.IO.Path.GetFullPath(path);

    /// <inheritdoc />
    public Journal? Load() => File.Exists(Path) ? JournalJson.Deserialize(File.ReadAllText(Path)) : null;

    /// <inheritdoc />
    public void Save(Journal journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(JournalJson.Serialize(journal));
            writer.WriteLine();
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(temp, Path, overwrite: true);
    }

    /// <inheritdoc />
    public void Delete() => File.Delete(Path);
}

/// <summary>An in-memory store, for tests and dry runs.</summary>
public sealed class MemoryJournalStore : IJournalStore
{
    /// <summary>The stored journal.</summary>
    public Journal? Current { get; private set; }

    /// <summary>Number of saves, to check that every change is written ahead.</summary>
    public int SaveCount { get; private set; }

    /// <inheritdoc />
    public Journal? Load() => Current;

    /// <inheritdoc />
    public void Save(Journal journal)
    {
        // Round-trip through JSON so tests catch anything the file format would lose.
        Current = JournalJson.Deserialize(JournalJson.Serialize(journal));
        SaveCount++;
    }

    /// <inheritdoc />
    public void Delete() => Current = null;
}

/// <summary>
/// An open journal: the entries in memory plus the store they are written to. Every <see cref="Add"/> and
/// <see cref="Remove"/> saves at once.
/// </summary>
public sealed class JournalSession
{
    private readonly IJournalStore _store;
    private readonly List<JournalEntry> _entries;
    private Journal _header;

    private JournalSession(IJournalStore store, Journal journal)
    {
        _store = store;
        _header = journal;
        _entries = [.. journal.Entries];
    }

    /// <summary>Name of the profile that was applied.</summary>
    public string Profile => _header.Profile;

    /// <summary>When the session started.</summary>
    public DateTimeOffset StartedAtUtc => _header.StartedAtUtc;

    /// <summary>Recorded changes, oldest first.</summary>
    public IReadOnlyList<JournalEntry> Entries => _entries;

    /// <summary>Starts a new journal. Nothing is written until the first change.</summary>
    /// <param name="store">Where to write it.</param>
    /// <param name="profile">Profile name.</param>
    /// <param name="ownerProcessId">ID of the zsets process.</param>
    /// <param name="time">Clock.</param>
    /// <returns>The session.</returns>
    public static JournalSession Start(IJournalStore store, string profile, int ownerProcessId, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        return new JournalSession(store, new Journal { Profile = profile, StartedAtUtc = time.GetUtcNow(), OwnerProcessId = ownerProcessId });
    }

    /// <summary>Opens the stored journal.</summary>
    /// <param name="store">Where it is.</param>
    /// <returns>The session, or null when no journal is stored.</returns>
    public static JournalSession? Open(IJournalStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return store.Load() is { } journal ? new JournalSession(store, journal) : null;
    }

    /// <summary>Records a change and saves the journal. Call it before making the change.</summary>
    /// <param name="entry">The change.</param>
    public void Add(JournalEntry entry)
    {
        _entries.Add(entry);
        Save();
    }

    /// <summary>Forgets a change (undone, failed or no longer relevant) and saves the journal.</summary>
    /// <param name="entry">The change.</param>
    public void Remove(JournalEntry entry)
    {
        _entries.Remove(entry);
        Save();
    }

    /// <summary>Removes several changes with one save.</summary>
    /// <param name="entries">The changes.</param>
    public void RemoveAll(IEnumerable<JournalEntry> entries)
    {
        var set = entries.ToHashSet();
        if (_entries.RemoveAll(set.Contains) > 0)
        {
            Save();
        }
    }

    /// <summary>Deletes the stored journal when no change is left in it; otherwise saves it.</summary>
    /// <returns>True when the journal was deleted.</returns>
    public bool Close()
    {
        if (_entries.Count == 0)
        {
            _store.Delete();
            return true;
        }

        Save();
        return false;
    }

    private void Save()
    {
        _header = _header with { Entries = [.. _entries] };
        _store.Save(_header);
    }
}
