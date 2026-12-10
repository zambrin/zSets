namespace ZSets.Service;

/// <summary>Appends timestamped lines to today's service log file. Logging never stops the service.</summary>
public static class ServiceLog
{
    private static readonly Lock Gate = new();

    /// <summary>Path of today's log file.</summary>
    public static string TodayFile => Path.Combine(ServicePaths.Logs, $"service-{DateTime.UtcNow:yyyyMMdd}.log");

    /// <summary>Appends text; every line gets the UTC time.</summary>
    /// <param name="text">One or more lines.</param>
    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(ServicePaths.Logs);
                var stamp = $"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} ";
                File.AppendAllLines(TodayFile, text.TrimEnd().Split('\n').Select(l => stamp + l.TrimEnd('\r')));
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
