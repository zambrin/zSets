using System.Reflection;
using System.Text;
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
          zsets --version                          Show the version and commit
          zsets --help                             Show this help

        Options for topology:
          --json         Print the raw snapshot as JSON (the test fixture format)
          --out <file>   Also write the JSON snapshot to <file>
          --from <file>  Read a saved JSON snapshot instead of this machine

        zsets topology only reads information. It changes nothing on the system.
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
                _ => Fail($"Unknown command: {string.Join(' ', args)}"),
            };
        }
        catch (Exception ex) when (ex is TopologyException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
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
