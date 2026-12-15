using System.IO.Compression;
using System.Text;
using ZSets.Core.Policies;
using ZSets.Core.SystemChecks;
using ZSets.Core.Topology;
using ZSets.Win32;

namespace ZSets.Cli;

/// <summary>
/// <c>zsets diag</c>: one zip with what is needed to understand a problem: version, topology, the journal, recent logs,
/// the process list (names only) and the dry-run plan of every shipped profile. It reads only; it changes nothing and
/// opens no process.
/// </summary>
internal static class DiagCommand
{
    private const int LogDays = 7;

    public static int Run(string[] options)
    {
        string? outFile = null;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--out" when i + 1 < options.Length:
                    outFile = options[++i];
                    break;
                default:
                    return Program.Fail($"Unknown option for diag: {options[i]}");
            }
        }

        outFile = Path.GetFullPath(outFile ?? $"zsets-diag-{DateTime.UtcNow:yyyyMMdd-HHmmss}Z.zip");
        using (var zip = ZipFile.Open(outFile, ZipArchiveMode.Create))
        {
            Add(zip, "version.txt", () =>
                $"""
                {Program.VersionText()}
                OS: {Environment.OSVersion.VersionString}
                64-bit OS: {Environment.Is64BitOperatingSystem}
                Elevated: {Environment.IsPrivilegedProcess}
                Captured (UTC): {DateTime.UtcNow:O}
                State folder: {AppPaths.Home}
                """);

            CpuTopology? topology = null;
            Add(zip, "topology.json", () =>
            {
                var snapshot = TopologyReader.Capture();
                topology = TopologyBuilder.Build(snapshot);
                return TopologyJson.Serialize(snapshot);
            });
            Add(zip, "topology.txt", () => topology is null ? "Topology could not be read; see topology.json." : TopologyReport.Format(topology));

            Add(zip, "pc-check.txt", () => SystemCheckReport.Format(SystemCheckList.RunAll(SystemCheckList.Create(Win32SystemReaders.Create()))));

            if (File.Exists(AppPaths.Journal))
            {
                Add(zip, "journal.json", () => File.ReadAllText(AppPaths.Journal));
            }

            var processes = ProcessLister.Snapshot();
            Add(zip, "processes.txt", () =>
            {
                var sb = new StringBuilder();
                foreach (var p in processes.OrderBy(p => p.SessionId).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
                {
                    sb.AppendLine($"{p.Id,7}  session {p.SessionId}  parent {p.ParentId,7}  created {p.CreationTime,20}  {p.Name}");
                }

                return sb.ToString();
            });

            if (topology is not null)
            {
                foreach (var name in BuiltInProfiles.Names)
                {
                    Add(zip, $"plans/{name}.txt", () =>
                        PlanReport.Format(PolicyEngine.Plan(topology, BuiltInProfiles.Find(name)!, processes, ProcessLister.CurrentSessionId())));
                }
            }

            if (Directory.Exists(AppPaths.Logs))
            {
                foreach (var log in new DirectoryInfo(AppPaths.Logs).GetFiles("zsets-*.log").OrderByDescending(f => f.Name).Take(LogDays))
                {
                    Add(zip, $"logs/{log.Name}", () => File.ReadAllText(log.FullName));
                }
            }
        }

        Console.WriteLine($"Diagnostics written to {outFile}");
        Console.WriteLine("It holds your CPU topology, the PC check, zSets logs and journal, and the names of running processes. Nothing else.");
        return 0;
    }

    /// <summary>Adds one text file; a failure becomes the file's content instead of stopping the whole zip.</summary>
    private static void Add(ZipArchive zip, string name, Func<string> content)
    {
        string text;
        try
        {
            text = content();
        }
#pragma warning disable CA1031 // Diagnostics must collect what it can and report the rest.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            text = $"Could not collect {name}: {ex.GetType().Name}: {ex.Message}";
        }

        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(text);
        if (!text.EndsWith('\n'))
        {
            writer.WriteLine();
        }
    }
}
