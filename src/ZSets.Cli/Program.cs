using System.Reflection;
using System.Text;
using ZSets.Core.Policies;
using ZSets.Core.Topology;
using ZSets.Win32;

namespace ZSets.Cli;

/// <summary>Entry point of <c>zsets.exe</c>.</summary>
internal static class Program
{
    private const string Usage = """
        zsets - CPU Sets policies for games on hybrid and multi-CCD CPUs

        Usage:
          zsets topology [--json] [--out <file>] [--from <file>]
                                                   Show the CPU topology as Windows reports it
          zsets profiles                           List the profiles shipped with zSets
          zsets plan <profile> [--from <file>]     Show what a profile would do on this machine (dry run)
          zsets apply <profile> [options]          Apply a profile; hold it until Enter/Ctrl+C, then restore
          zsets restore                            Undo every recorded zSets change
          zsets status                             Show whether a profile is applied and what would be undone
          zsets power plans                        List the zSets power plans (boost and your own) and who uses them
          zsets power show <plan>                  A plan's settings, what each does and today's value
          zsets power save <plan.json>             Save a plan of your own through the service (replaces one of that name)
          zsets power delete <plan>                Delete a saved plan that no profile or rule uses
          zsets power install <plan> [--force]     Install a plan into Windows as "zSets · <plan>" (never activated)
          zsets power uninstall <plan>             Remove an installed plan from Windows
          zsets power import <file.pow> [--name <plan>] [--save | --install-whole]
                                                   Show what a .pow file does; save its known settings as a
                                                   zSets plan, or install the whole file into Windows
          zsets power [<profile>]                  Show the active power plan and the settings zSets knows;
                                                   with a profile, what its session plan would change
          zsets display                            Show each display's overlay (MPO) planes and the MPO registry values
          zsets check                              Show the Windows and hardware settings that matter for games (read only)
          zsets present <game> [options]           Record a few seconds of the running game with PresentMon and show
                                                   how its frames reach the screen (present mode)
          zsets mpo default|lowfps|off|undo        Switch MPO (elevated; applies after a restart)
          zsets diag [--out <file>]                Write a diagnostics zip (topology, logs, journal, process names)
          zsets service <command>                  Run zSets in the background: apply when the game starts
          zsets sets [<command>]                   Process Sets: keep an app and its children on chosen cores
          zsets --version                          Show the version and commit
          zsets --help                             Show this help

        Options for topology:
          --json         Print the raw snapshot as JSON (the test fixture format)
          --out <file>   Also write the JSON snapshot to <file>
          --from <file>  Read a saved JSON snapshot instead of this machine

        Options for plan:
          <profile>      A shipped profile name (see zsets profiles) or a path to a profile .json file
          --from <file>  Plan against a saved topology snapshot instead of this machine's CPU

        Options for apply:
          <profile> | --profile <profile>
                         A shipped profile name or a path to a profile .json file
          --dry-run      Print the plan and change nothing (same as zsets plan)
          --detach       Apply once and exit; the changes stay until zsets restore
          --duration <s> Hold for <s> seconds, then restore (for scripted benchmark runs)
          --interval <s> How often to look for new processes while holding (default 2)

        Options for present:
          <game>              A running process name (cs2.exe) or process ID
          --seconds <s>       How long to record (default 5)
          --presentmon <exe>  PresentMon.exe to use (default: next to zsets.exe, then PATH)
          --keep <file>       Keep the PresentMon CSV at <file>
          --from <file>       Summarize a PresentMon CSV instead of recording

        Modes for mpo (ADR-0018; the values from before zSets' first change are saved, zsets mpo undo puts them back):
          default   Delete the three values: Windows decides
          lowfps    OverlayMinFPS 0: MPO stays on and keeps low frame rate games on overlay planes
          off       DisableOverlays 1 and OverlayTestMode 5: MPO off on old and new Windows builds

        Commands for service (install, uninstall, start, stop and restore need an elevated terminal):
          install [<profile>...]  Copy zsets.exe to Program Files, register the zSets service and start it
          uninstall [--remove-plans | --keep-plans]
                                  Stop the service (restoring everything) and remove it; asks whether to
                                  remove the zSets power plans installed in Windows
          start | stop            Start or stop the service; stopping restores everything it applied
          status                  Show what the service is doing
          use <profile>...        Enable these profiles (first running game wins); --none disables all
          pause | resume          Restore now and stop applying / apply again
          restore                 Undo a service journal by hand while the service is stopped

        Commands for sets (through the service; no elevation needed):
          list                    Rules, the processes each one owns now, and what is left to undo (default)
          add <app> [--cores efficiency|performance|<layout.json>] [--no-children] [--disabled] [--power <plan>]
                                  Add or replace the rule for <app> (image name, such as obs64) and apply it now
          remove <app>            Restore the app's processes and delete its rule
          enable <app> | disable <app>
                                  Apply a rule again / restore and keep it
          plan <app> [--cores ...] [--no-children]
                                  Dry run: what the rule would take now, changes nothing
          A rule always wins over a game session; the game of an enabled profile cannot have one.

        zsets topology, profiles, plan, status, power, display and diag only read information: they change nothing and open no
        process handle. zsets apply records every change, with the value it replaced, in an undo journal before making
        it; zsets restore (or stopping zsets apply) puts the old values back. The game only ever gets a CPU Set.
        A profile with a power section in Session mode (or a rule with --power) also activates a copy of the active power
        plan while the game or app runs; with the service, games and apps share one copy. The user's own plans are never
        edited.
        State, journal and logs: %LOCALAPPDATA%\zSets (or ZSETS_HOME).
        """;

    /// <summary>
    /// Shows every character (·, →, …) without changing the console's code page. Setting UTF-8 here used to call
    /// SetConsoleOutputCP(65001) on the shared console: Windows PowerShell 5.1 still decoded captured output with the
    /// code page it started with, so "zSets · boost" came out as "zSets ┬╖ boost", and so did powercfg run after zsets.
    /// On a real console, UTF-16 writes through WriteConsoleW and leaves the code page alone; when output goes to a pipe
    /// or file, the console's own code page is kept, which is what PowerShell decodes with.
    /// </summary>
    private static void UseConsoleEncoding()
    {
        if (OperatingSystem.IsWindows() && !Console.IsOutputRedirected && !Console.IsErrorRedirected)
        {
            Console.OutputEncoding = Encoding.Unicode;
        }
    }

    private static int Main(string[] args)
    {
        UseConsoleEncoding();
        try
        {
            return args switch
            {
                [] or ["--help" or "-h" or "help"] => Help(),
                ["--version" or "-v" or "version"] => Version(),
                ["topology", .. var rest] => Topology(rest),
                ["profiles"] => Profiles(),
                ["plan", .. var rest] => Plan(rest),
                ["apply", .. var rest] => ServiceCommand.GuardApply(rest) ?? ApplyCommand.Run(rest),
                ["restore", .. var rest] => RestoreCommand.Restore(rest),
                ["status", .. var rest] => RestoreCommand.Status(rest),
                ["diag", .. var rest] => DiagCommand.Run(rest),
                ["service", .. var rest] => ServiceCommand.Run(rest),
                ["sets", .. var rest] => SetsCommand.Run(rest),
                ["power", "plans"] => PowerCommand.Plans(),
                ["power", "show", var plan] => PowerCommand.Show(plan),
                ["power", "save", var file] => PowerCommand.Save(file),
                ["power", "delete", var plan] => PowerCommand.Delete(plan),
                ["power", "install", var plan, .. var rest] => PowerCommand.Install(plan, rest),
                ["power", "uninstall", var plan] => PowerCommand.Uninstall(plan),
                ["power", "import", var file, .. var rest] => PowerCommand.Import(file, rest),
                ["power", .. var rest] => PowerCommand.Run(rest),
                ["display", .. var rest] => DisplayCommand.Display(rest),
                ["check", .. var rest] => PcCheck(rest),
                ["present", .. var rest] => DisplayCommand.Present(rest),
                ["mpo", .. var rest] => DisplayCommand.Mpo(rest),
                _ => Fail($"Unknown command: {string.Join(' ', args)}"),
            };
        }
        catch (Exception ex) when (ex is TopologyException or FormatException or PolicyException or ZSets.Core.Applying.JournalException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    /// <summary><c>zsets check</c>: the app's PC check page as text (read only, no elevation).</summary>
    private static int PcCheck(string[] options)
    {
        if (options.Length > 0)
        {
            return Fail($"Unknown option for check: {string.Join(' ', options)}");
        }

        var checks = ZSets.Core.SystemChecks.SystemCheckList.Create(Win32SystemReaders.Create());
        Console.Write(ZSets.Core.SystemChecks.SystemCheckReport.Format(ZSets.Core.SystemChecks.SystemCheckList.RunAll(checks)));
        return 0;
    }

    private static int Topology(string[] options)
    {
        var json = false;
        string? outFile = null;
        string? fromFile = null;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--json":
                    json = true;
                    break;
                case "--out" when i + 1 < options.Length:
                    outFile = options[++i];
                    break;
                case "--from" when i + 1 < options.Length:
                    fromFile = options[++i];
                    break;
                default:
                    return Fail($"Unknown option for topology: {options[i]}");
            }
        }

        var snapshot = fromFile is null
            ? TopologyReader.Capture()
            : TopologyJson.Deserialize(File.ReadAllText(fromFile));
        var text = TopologyJson.Serialize(snapshot);
        if (outFile is not null)
        {
            File.WriteAllText(outFile, text + Environment.NewLine);
        }

        Console.Write(json ? text + Environment.NewLine : TopologyReport.Format(TopologyBuilder.Build(snapshot)));
        if (outFile is not null && !json)
        {
            Console.WriteLine();
            Console.WriteLine($"Snapshot written to {Path.GetFullPath(outFile)}");
        }

        return 0;
    }

    private static int Profiles()
    {
        foreach (var name in BuiltInProfiles.Names)
        {
            var profile = BuiltInProfiles.Find(name)!;
            Console.WriteLine($"{name,-20} {profile.Policy,-15} {profile.Description}");
        }

        Console.WriteLine();
        Console.WriteLine("Try: zsets plan cs2-inverse");
        return 0;
    }

    private static int Plan(string[] options)
    {
        string? profileArg = null;
        string? fromFile = null;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--from" when i + 1 < options.Length:
                    fromFile = options[++i];
                    break;
                case var o when !o.StartsWith("--", StringComparison.Ordinal) && profileArg is null:
                    profileArg = o;
                    break;
                default:
                    return Fail($"Unknown option for plan: {options[i]}");
            }
        }

        if (profileArg is null)
        {
            return Fail("plan needs a profile name or file. See: zsets profiles");
        }

        var profile = LoadProfile(profileArg);

        var snapshot = fromFile is null
            ? TopologyReader.Capture()
            : TopologyJson.Deserialize(File.ReadAllText(fromFile));
        var topology = TopologyBuilder.Build(snapshot);
        var plan = PolicyEngine.Plan(topology, profile, ProcessLister.Snapshot(), ProcessLister.CurrentSessionId());

        Console.WriteLine($"CPU         {topology.ProcessorName}");
        Console.Write(PlanReport.Format(plan));
        Console.WriteLine();
        Console.WriteLine("Dry run: nothing was changed. To apply it: zsets apply " + profileArg);
        return 0;
    }

    /// <summary>Loads a profile from a file path or by shipped name.</summary>
    /// <param name="profileArg">Path or name.</param>
    /// <returns>The validated profile.</returns>
    internal static Profile LoadProfile(string profileArg) =>
        File.Exists(profileArg)
            ? ProfileJson.Deserialize(File.ReadAllText(profileArg))
            : BuiltInProfiles.Find(profileArg)
                ?? throw new PolicyException($"No profile file or shipped profile named '{profileArg}'. See: zsets profiles");

    /// <summary>The version line: <c>zsets 0.1.0-alpha.0.12+sha</c>.</summary>
    /// <returns>Text.</returns>
    internal static string VersionText()
    {
        var info = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return $"zsets {info ?? "unknown"}";
    }

    private static int Version()
    {
        Console.WriteLine(VersionText());
        return 0;
    }

    private static int Help()
    {
        Console.WriteLine(Usage);
        return 0;
    }

    internal static int Fail(string message)
    {
        Console.Error.WriteLine($"error: {message}");
        Console.Error.WriteLine();
        Console.Error.WriteLine(Usage);
        return 2;
    }
}
