using System.Text.Json;

namespace ZSets.Core.Watching;

/// <summary>
/// The service's activity (ADR-0017): <see cref="ServiceEvent"/>s as JSON lines in a file, kept to the newest
/// <see cref="Keep"/> events. Thread-safe. A file that cannot be read or written never stops the service: the log
/// then lives in memory only.
/// </summary>
public sealed class ActivityLog
{
    /// <summary>Events kept in the file and in memory.</summary>
    public const int Keep = 2000;

    /// <summary>Most events one <see cref="Since"/> call returns.</summary>
    public const int PageSize = 500;

    private readonly string? _file;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly List<ServiceEvent> _events = [];
    private long _seq;
    private int _fileLines;

    /// <summary>Opens the log and loads what the file holds.</summary>
    /// <param name="file">JSON lines file, or null for memory only.</param>
    /// <param name="time">Clock.</param>
    public ActivityLog(string? file, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _file = file;
        _time = time;
        Load();
    }

    /// <summary>Sequence number of the newest event, 0 when empty.</summary>
    public long LastSeq
    {
        get
        {
            lock (_gate)
            {
                return _seq;
            }
        }
    }

    /// <summary>Adds an event and appends it to the file.</summary>
    /// <param name="kind">One of <see cref="ServiceEventKinds"/>.</param>
    /// <param name="message">Plain words.</param>
    /// <param name="profile">Profile, app or plan, or null.</param>
    /// <returns>The event.</returns>
    public ServiceEvent Add(string kind, string message, string? profile = null)
    {
        lock (_gate)
        {
            var e = new ServiceEvent(++_seq, kind, _time.GetUtcNow(), profile, message);
            _events.Add(e);
            if (_events.Count > Keep)
            {
                _events.RemoveRange(0, _events.Count - Keep);
            }

            if (++_fileLines > Keep * 2)
            {
                TryWrite(Rewrite);
            }
            else
            {
                TryWrite(() => File.AppendAllText(_file!, JsonSerializer.Serialize(e, ServiceJsonContext.Default.ServiceEvent) + "\n"));
            }

            return e;
        }
    }

    /// <summary>Events after <paramref name="since"/>, oldest first, at most <see cref="PageSize"/>.</summary>
    /// <param name="since">Sequence number the caller has, 0 for everything kept.</param>
    /// <returns>The events.</returns>
    public IReadOnlyList<ServiceEvent> Since(long since)
    {
        lock (_gate)
        {
            return [.. _events.Where(e => e.Seq > since).Take(PageSize)];
        }
    }

    private void Load()
    {
        if (_file is null || !File.Exists(_file))
        {
            return;
        }

        try
        {
            TryWrite(() =>
            {
                foreach (var line in File.ReadLines(_file))
                {
                    try
                    {
                        if (JsonSerializer.Deserialize(line, ServiceJsonContext.Default.ServiceEvent) is { } e)
                        {
                            _events.Add(e);
                        }
                    }
                    catch (JsonException)
                    {
                        // A torn last line after a crash; skip it.
                    }
                }
            });
        }
        finally
        {
            // Even after a failed read, number new events after the newest one seen so none is reused.
            _events.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            if (_events.Count > Keep)
            {
                _events.RemoveRange(0, _events.Count - Keep);
            }

            _seq = _events.Count == 0 ? 0 : _events[^1].Seq;
        }

        TryWrite(Rewrite);
    }

    private void Rewrite()
    {
        var temp = _file + ".tmp";
        File.WriteAllLines(temp, _events.Select(e => JsonSerializer.Serialize(e, ServiceJsonContext.Default.ServiceEvent)));
        File.Move(temp, _file!, overwrite: true);
        _fileLines = _events.Count;
    }

    private void TryWrite(Action action)
    {
        if (_file is null)
        {
            return;
        }

        try
        {
            action();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
