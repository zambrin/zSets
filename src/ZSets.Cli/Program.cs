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
          zsets --version                          Show the version and commit
          zsets --help                             Show this help

        Options for topology:
          --json         Print the raw snapshot as JSON (the test fixture format)
          --out <file>   Also write the JSON snapshot to <file>
          --from <file>  Read a saved JSON snapshot instead of this machine

        Options for plan:
          <profile>      A shipped profile name (see zsets profiles) or a path to a profile .json file
          --from <file>  Plan against a saved topology snapshot instead of this machine's CPU

        zsets topology, profiles and plan only read information. They change nothing on the system and open no
        process handle.
        """;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            return args switch
            {
                [] or ["--help" or "-h" or "help"] => Help(),
                ["--version" or "-v" or "version"] => Version(),
                ["topology", .. var rest] => Topology(rest),
                ["profiles"] => Profiles(),
                ["plan", .. var rest] => Plan(rest),
                _ => Fail($"Unknown command: {string.Join(' ', args)}"),
            };
        }
        catch (Exception ex) when (ex is TopologyException or PolicyException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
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

        var profile = File.Exists(profileArg)
            ? ProfileJson.Deserialize(File.ReadAllText(profileArg))
            : BuiltInProfiles.Find(profileArg)
                ?? throw new PolicyException($"No profile file or shipped profile named '{profileArg}'. See: zsets profiles");

        var snapshot = fromFile is null
            ? TopologyReader.Capture()
            : TopologyJson.Deserialize(File.ReadAllText(fromFile));
        var topology = TopologyBuilder.Build(snapshot);
        var plan = PolicyEngine.Plan(topology, profile, ProcessLister.Snapshot(), ProcessLister.CurrentSessionId());

        Console.WriteLine($"CPU         {topology.ProcessorName}");
        Console.Write(PlanReport.Format(plan));
        Console.WriteLine();
        Console.WriteLine("Dry run: nothing was changed. Applying plans comes with zsets apply (milestone 5).");
        return 0;
    }

    private static int Version()
    {
        var info = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Console.WriteLine($"zsets {info ?? "unknown"}");
        return 0;
    }

    private static int Help()
    {
        Console.WriteLine(Usage);
        return 0;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine($"error: {message}");
        Console.Error.WriteLine();
        Console.Error.WriteLine(Usage);
        return 2;
    }
}
