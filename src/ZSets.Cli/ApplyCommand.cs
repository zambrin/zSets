using System.Globalization;
using System.Runtime.InteropServices;
using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.Topology;
using ZSets.Win32;

namespace ZSets.Cli;

/// <summary>
/// <c>zsets apply</c>: applies a profile and, by default, holds it until the user stops zsets, then restores
/// everything. While holding it re-plans every few seconds, so a game started (or restarted) later is picked up.
/// </summary>
internal static class ApplyCommand
{
    /// <summary>Name of the event a running <c>zsets apply</c> waits on; <c>zsets restore</c> sets it.</summary>
    public const string StopEventName = @"Local\zSets.Apply.Stop";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Run(string[] options)
    {
        string? profileArg = null;
        string? fromFile = null;
        var dryRun = false;
        var detach = false;
        var interval = TimeSpan.FromSeconds(2);
        TimeSpan? duration = null;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--profile" when i + 1 < options.Length && profileArg is null:
                    profileArg = options[++i];
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--detach":
                    detach = true;
                    break;
                case "--from" when i + 1 < options.Length:
                    fromFile = options[++i];
                    break;
                case "--interval" when i + 1 < options.Length && TryParseSeconds(options[i + 1], out var s) && s >= TimeSpan.FromSeconds(1):
                    interval = s;
                    i++;
                    break;
                case "--duration" when i + 1 < options.Length && TryParseSeconds(options[i + 1], out var d):
                    duration = d;
                    i++;
                    break;
                case var o when !o.StartsWith("--", StringComparison.Ordinal) && profileArg is null:
                    profileArg = o;
                    break;
                default:
                    return Program.Fail($"Unknown or incomplete option for apply: {options[i]}");
            }
        }

        if (profileArg is null)
        {
            return Program.Fail("apply needs a profile name or file. See: zsets profiles");
        }

        if (fromFile is not null && !dryRun)
        {
            return Program.Fail("--from only works with --dry-run: a saved topology cannot be applied to this machine.");
        }

        if (detach && duration is not null)
        {
            return Program.Fail("--detach and --duration do not go together.");
        }

        var profile = Program.LoadProfile(profileArg);
        var snapshot = fromFile is null ? TopologyReader.Capture() : TopologyJson.Deserialize(File.ReadAllText(fromFile));
        var topology = TopologyBuilder.Build(snapshot);
        var session = ProcessLister.CurrentSessionId();

        if (dryRun)
        {
            var plan = PolicyEngine.Plan(topology, profile, ProcessLister.Snapshot(), session);
            Console.WriteLine($"CPU         {topology.ProcessorName}");
            Console.Write(PlanReport.Format(plan));
            Console.WriteLine();
            Console.WriteLine("Dry run: nothing was changed and no process was opened.");
            return 0;
        }

        // One applying zsets at a time: the stop event doubles as the lock.
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName, out var createdNew);
        if (!createdNew)
        {
            Console.Error.WriteLine("error: another zsets apply is running. Stop it first (Ctrl+C in its window, or zsets restore).");
            return 1;
        }

        var store = new FileJournalStore(AppPaths.Journal);
        var control = new Win32ProcessControl();
        var power = new Win32PowerControl();
        if (JournalSession.Open(store) is { } leftover)
        {
            // We hold the stop event, so no other zsets apply owns this journal: it was left by a crash, a kill or a
            // reboot. Replay it first (ADR-0006).
            if (leftover.Entries.Count > 0)
            {
                Console.WriteLine($"Undoing {leftover.Entries.Count} change(s) left by an earlier session of profile {leftover.Profile}...");
                var replay = ApplyReport.FormatRestore(Restorer.Restore(control, leftover, power));
                RunLog.Write("replay of a leftover journal" + Environment.NewLine + replay);
                Console.Write(replay);
                if (leftover.Entries.Count > 0)
                {
                    Console.Error.WriteLine($"error: {leftover.Entries.Count} change(s) could not be undone and stay in {store.Path}. Run zsets restore from an elevated terminal.");
                    return 1;
                }
            }
            else
            {
                leftover.Close();
            }

            LogonRestore.Unregister();
        }

        var journal = JournalSession.Start(store, profile.Name, Environment.ProcessId, TimeProvider.System);
        var applier = new Applier(control, journal, TimeProvider.System);
        var powerSession = new PowerSession(power, journal, profile, TimeProvider.System, PowerCommand.Catalog);
        var gate = new Lock();
        var restored = false;

        RunLog.Write($"apply {profile.Name} (policy {profile.Policy}, {(detach ? "detach" : "hold")}) · elevated {Environment.IsPrivilegedProcess} · journal {store.Path}");
        Console.WriteLine($"CPU         {topology.ProcessorName}");

        // Ctrl+C / Ctrl+Break: ask the loop to stop. Closing the window, log off and shutdown: restore right here,
        // because Windows ends the process a few seconds after the handler returns.
        void AskStop(PosixSignalContext context)
        {
            context.Cancel = true;
            stop.Set();
        }

        void RestoreNow(PosixSignalContext context)
        {
            RestoreOnce();
            context.Cancel = false;
        }

        void RestoreOnce()
        {
            lock (gate)
            {
                if (restored)
                {
                    return;
                }

                var outcomes = Restorer.Restore(control, journal, power);
                restored = true;
                if (journal.Entries.Count == 0)
                {
                    LogonRestore.Unregister();
                }

                var text = ApplyReport.FormatRestore(outcomes);
                RunLog.Write(text);
                Console.Write(text);
            }
        }

        using var sigInt = detach ? null : PosixSignalRegistration.Create(PosixSignal.SIGINT, AskStop);
        using var sigQuit = detach ? null : PosixSignalRegistration.Create(PosixSignal.SIGQUIT, AskStop);
        using var sigHup = detach ? null : PosixSignalRegistration.Create(PosixSignal.SIGHUP, RestoreNow);
        using var sigTerm = detach ? null : PosixSignalRegistration.Create(PosixSignal.SIGTERM, RestoreNow);

        if (!detach && !Console.IsInputRedirected)
        {
            var reader = new Thread(() =>
            {
                Console.ReadLine();
                stop.Set();
            })
            { IsBackground = true, Name = "zsets stdin" };
            reader.Start();
        }

        var deadline = duration is { } dur ? DateTime.UtcNow + dur : (DateTime?)null;
        var first = true;
        while (true)
        {
            var processes = ProcessLister.Snapshot();
            var plan = PolicyEngine.Plan(topology, profile, processes, session);
            IReadOnlyList<ActionOutcome> outcomes;
            IReadOnlyList<RestoreOutcome> released;
            PowerOutcome powerOutcome;
            lock (gate)
            {
                if (restored)
                {
                    break;
                }

                // First undo what no longer fits (Steam after the game exits), then apply the plan (ADR-0014).
                released = applier.Release(plan, processes.Select(p => p.Id));
                outcomes = applier.Apply(plan, processes.Select(p => p.Id));

                // The session power plan follows the game: on while it runs, off when it exits (ADR-0015).
                powerOutcome = powerSession.Update(plan.GameProcesses.Count > 0);
                if (powerOutcome.Change == PowerChange.Activated && LogonRestore.Register() is { } why)
                {
                    RunLog.Write($"could not register zsets restore at next logon: {why}");
                }
            }

            if (powerOutcome.Change != PowerChange.None)
            {
                RunLog.Write(powerOutcome.Message);
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} {powerOutcome.Message}");
            }

            if (released.Count > 0)
            {
                var text = ApplyReport.FormatRestore(released);
                RunLog.Write("released (left its side):" + Environment.NewLine + text);
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} released (left the game chain or changed side):");
                Console.Write(text);
            }

            Report(plan, outcomes, first);
            if (first)
            {
                first = false;
                if (detach)
                {
                    Console.WriteLine();
                    Console.WriteLine($"Applied and detached. The changes stay until you run: zsets restore (journal: {store.Path})");
                    return 0;
                }

                Console.WriteLine();
                Console.WriteLine(deadline is null
                    ? "Holding. New matching processes are picked up every few seconds. Press Enter or Ctrl+C to restore and exit."
                    : string.Create(Inv, $"Holding for {duration!.Value.TotalSeconds:0} s, then restoring. Press Enter or Ctrl+C to stop earlier."));
            }

            var wait = interval;
            if (deadline is { } end)
            {
                var left = end - DateTime.UtcNow;
                if (left <= TimeSpan.Zero)
                {
                    break;
                }

                wait = left < wait ? left : wait;
            }

            if (stop.WaitOne(wait))
            {
                break;
            }
        }

        Console.WriteLine();
        Console.WriteLine("Restoring...");
        RestoreOnce();
        return journal.Entries.Count == 0 ? 0 : 3;
    }

    private static void Report(PolicyPlan plan, IReadOnlyList<ActionOutcome> outcomes, bool first)
    {
        if (first)
        {
            Console.Write(PlanReport.Format(plan));
            Console.WriteLine();
            Console.WriteLine("Applied:");
            Console.Write(outcomes.Count == 0 ? "  (nothing to do)" + Environment.NewLine : ApplyReport.FormatApply(outcomes));
            Console.WriteLine($"Result: {ApplyReport.Summary(outcomes)}");
            RunLog.Write(ApplyReport.FormatApply(outcomes) + "Result: " + ApplyReport.Summary(outcomes));
            return;
        }

        if (outcomes.Count == 0)
        {
            return;
        }

        RunLog.Write(ApplyReport.FormatApply(outcomes));
        // On later passes only show what changed something or failed; short-lived processes that exited are noise.
        var shown = outcomes.Where(o => o.Status is not (ActionStatus.ProcessExited or ActionStatus.AlreadySet)).ToList();
        if (shown.Count > 0)
        {
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} new processes:");
            Console.Write(ApplyReport.FormatApply(shown));
        }
    }

    private static bool TryParseSeconds(string text, out TimeSpan value)
    {
        var ok = double.TryParse(text.TrimEnd('s'), NumberStyles.Float, Inv, out var seconds) && seconds > 0;
        value = ok ? TimeSpan.FromSeconds(seconds) : default;
        return ok;
    }
}
