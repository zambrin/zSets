namespace ZSets.Cli;

/// <summary>
/// Where zsets keeps its state: <c>%LOCALAPPDATA%\zSets</c>, or the folder in the <c>ZSETS_HOME</c> environment
/// variable (used by tests and by the lab to keep runs apart).
/// </summary>
internal static class AppPaths
{
    /// <summary>The state folder.</summary>
    public static string Home { get; } = Environment.GetEnvironmentVariable("ZSETS_HOME") is { Length: > 0 } custom
        ? Path.GetFullPath(custom)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "zSets");

    /// <summary>The undo journal.</summary>
    public static string Journal => Path.Combine(Home, "journal.json");

    /// <summary>Log files, one per day.</summary>
    public static string Logs => Path.Combine(Home, "logs");
}

/// <summary>Appends timestamped lines to today's log file. Logging never stops zsets: write errors are ignored.</summary>
internal static class RunLog
{
    private static readonly Lock Gate = new();

    /// <summary>Path of today's log file.</summary>
    public static string TodayFile => Path.Combine(AppPaths.Logs, $"zsets-{DateTime.UtcNow:yyyyMMdd}.log");

    /// <summary>Appends text; every line gets the UTC time and the process ID.</summary>
    /// <param name="text">One or more lines.</param>
    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.Logs);
                var stamp = $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} [{Environment.ProcessId}] ";
                var lines = text.TrimEnd().Split('\n').Select(l => stamp + l.TrimEnd('\r'));
                File.AppendAllLines(TodayFile, lines);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
