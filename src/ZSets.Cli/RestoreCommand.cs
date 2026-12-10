using System.Diagnostics;
using ZSets.Core.Applying;
using ZSets.Win32;

namespace ZSets.Cli;

/// <summary><c>zsets restore</c> and <c>zsets status</c>.</summary>
internal static class RestoreCommand
{
    private static readonly TimeSpan OwnerTimeout = TimeSpan.FromSeconds(15);

    public static int Restore(string[] options)
    {
        if (options.Length > 0)
        {
            return Program.Fail($"Unknown option for restore: {options[0]}");
        }

        var store = new FileJournalStore(AppPaths.Journal);

        // A holding zsets apply owns the journal: ask it to stop, and it restores on its way out.
        if (EventWaitHandle.TryOpenExisting(ApplyCommand.StopEventName, out var stop))
        {
            using (stop)
            {
                Console.WriteLine("Asking the running zsets apply to restore and exit...");
                stop.Set();
                var waited = Stopwatch.StartNew();
                while (waited.Elapsed < OwnerTimeout && EventWaitHandle.TryOpenExisting(ApplyCommand.StopEventName, out var still))
                {
                    still.Dispose();
                    Thread.Sleep(200);
                }
            }
        }

        var journal = JournalSession.Open(store);
        if (journal is null)
        {
            LogonRestore.Unregister();
            Console.WriteLine("Nothing to restore: no zSets changes are recorded.");
            return 0;
        }

        Console.WriteLine($"Restoring {journal.Entries.Count} change(s) from profile {journal.Profile}...");
        var outcomes = Restorer.Restore(new Win32ProcessControl(), journal, new Win32PowerControl());
        var text = ApplyReport.FormatRestore(outcomes);
        RunLog.Write("restore" + Environment.NewLine + text);
        Console.Write(text);
        if (journal.Entries.Count > 0)
        {
            Console.WriteLine($"{journal.Entries.Count} change(s) could not be undone and stay in {store.Path}. Try zsets restore from an elevated terminal.");
            return 3;
        }

        LogonRestore.Unregister();
        return 0;
    }

    public static int Status(string[] options)
    {
        if (options.Length > 0)
        {
            return Program.Fail($"Unknown option for status: {options[0]}");
        }

        var running = EventWaitHandle.TryOpenExisting(ApplyCommand.StopEventName, out var stop);
        stop?.Dispose();
        var journal = JournalSession.Open(new FileJournalStore(AppPaths.Journal));
        Console.WriteLine(running ? "zsets apply is running (holding)." : "No zsets apply is running.");
        Console.Write(journal is null || journal.Entries.Count == 0
            ? "No zSets changes are active." + Environment.NewLine
            : ApplyReport.FormatJournal(journal));
        Console.WriteLine($"Power plan: {PowerCommand.ActivePlanText(new Win32PowerControl())}");
        Console.WriteLine($"State folder: {AppPaths.Home}");
        return 0;
    }
}
