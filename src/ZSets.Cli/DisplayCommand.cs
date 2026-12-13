using System.Diagnostics;
using System.Globalization;
using ZSets.Core.Display;
using ZSets.Core.Policies;
using ZSets.Win32;

namespace ZSets.Cli;

/// <summary>
/// The MPO commands (ADR-0018): <c>zsets display</c> (planes and registry values, read only), <c>zsets present</c>
/// (present mode of a running game through PresentMon) and <c>zsets mpo</c> (switch MPO, elevated).
/// </summary>
internal static class DisplayCommand
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Where the MPO backup lives: <c>%ProgramData%\zSets</c> (system setting), or <c>ZSETS_HOME</c>.</summary>
    public static string BackupPath => Path.Combine(
        Environment.GetEnvironmentVariable("ZSETS_HOME") is { Length: > 0 } custom
            ? Path.GetFullPath(custom)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "zSets"),
        "mpo-backup.json");

    public static int Display(string[] options)
    {
        if (options.Length > 0)
        {
            return Program.Fail($"Unknown option for display: {string.Join(' ', options)}");
        }

        IReadOnlyList<DisplayPlanes> displays;
        try
        {
            displays = DisplayReader.Read();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Console.WriteLine($"The display configuration could not be read ({ex.Message}).");
            displays = [];
        }

        var values = new MpoSwitch(new Win32MpoRegistry(), new FileMpoBackupStore(BackupPath), TimeProvider.System).ReadAll();
        Console.Write(DisplayReport.Format(displays, values.IsOk ? values.Value : null));
        if (File.Exists(BackupPath))
        {
            Console.WriteLine();
            Console.WriteLine($"Values from before zSets changed them are saved in {BackupPath} (zsets mpo undo).");
        }

        return 0;
    }

    public static int Present(string[] options)
    {
        string? target = null;
        string? fromCsv = null;
        string? keepCsv = null;
        string? presentMon = null;
        var seconds = 5;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--from" when i + 1 < options.Length:
                    fromCsv = options[++i];
                    break;
                case "--keep" when i + 1 < options.Length:
                    keepCsv = options[++i];
                    break;
                case "--presentmon" when i + 1 < options.Length:
                    presentMon = options[++i];
                    break;
                case "--seconds" when i + 1 < options.Length && int.TryParse(options[i + 1], NumberStyles.Integer, Inv, out var s) && s is >= 1 and <= 60:
                    seconds = s;
                    i++;
                    break;
                case var o when !o.StartsWith("--", StringComparison.Ordinal) && target is null:
                    target = o;
                    break;
                default:
                    return Program.Fail($"Unknown option for present: {options[i]}");
            }
        }

        int? pid = null;
        string csvPath;
        if (fromCsv is not null)
        {
            csvPath = fromCsv;
        }
        else
        {
            if (target is null)
            {
                return Program.Fail("present needs a running game: zsets present cs2.exe (or a process ID)");
            }

            pid = FindProcess(target);
            if (pid is null)
            {
                Console.Error.WriteLine($"error: no running process matches '{target}' in this session.");
                return 1;
            }

            var exe = presentMon ?? FindPresentMon();
            if (exe is null)
            {
                Console.Error.WriteLine("error: PresentMon.exe not found next to zsets.exe or on PATH. Give it with --presentmon <path>.");
                return 1;
            }

            if (!Environment.IsPrivilegedProcess)
            {
                Console.Error.WriteLine("note: PresentMon needs an elevated terminal (or the Performance Log Users group) to start its ETW session.");
            }

            csvPath = keepCsv ?? Path.Combine(Path.GetTempPath(), $"zsets-present-{pid}-{DateTime.UtcNow:yyyyMMddHHmmss}.csv");
            Console.WriteLine(string.Create(Inv, $"Recording {seconds} s of frames of process {pid} with {exe} ..."));
            var exit = RunPresentMon(exe, pid.Value, seconds, csvPath);
            if (exit != 0 || !File.Exists(csvPath))
            {
                Console.Error.WriteLine(string.Create(Inv, $"error: PresentMon exited with {exit} and wrote no CSV. Is the game showing frames, and is the terminal elevated?"));
                return 1;
            }
        }

        PresentSummary summary;
        using (var reader = new StreamReader(csvPath))
        {
            summary = PresentPath.Summarize(reader, pid);
        }

        if (fromCsv is null && keepCsv is null)
        {
            File.Delete(csvPath);
        }

        if (summary.Main is not { } main)
        {
            Console.Error.WriteLine("error: the capture has no frames. Keep the game in front while it records.");
            return 1;
        }

        var values = new MpoSwitch(new Win32MpoRegistry(), new FileMpoBackupStore(BackupPath), TimeProvider.System).ReadAll();
        var askedOff = values.IsOk && MpoSettings.AsksMpoOff(values.Value!);
        Console.WriteLine();
        Console.WriteLine(string.Create(Inv, $"Game        {string.Join(", ", summary.Applications)} · {summary.TotalFrames} frames"));
        Console.WriteLine($"Result      {PresentPath.Headline(main.Mode)} ({PresentPath.Quality(main.Mode)})");
        Console.WriteLine();
        foreach (var share in summary.Modes)
        {
            Console.WriteLine(string.Create(Inv, $"  {share.Share,6:P1}  {share.Frames,6}  {share.Name}"));
        }

        var causes = PresentPath.Causes(main.Mode, askedOff);
        if (causes.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("Likely causes, most likely first:");
            foreach (var cause in causes)
            {
                Console.WriteLine($"  - {cause}");
            }
        }

        if (keepCsv is not null)
        {
            Console.WriteLine();
            Console.WriteLine($"CSV kept at {Path.GetFullPath(keepCsv)}");
        }

        return 0;
    }

    public static int Mpo(string[] options)
    {
        if (options.Length != 1)
        {
            return Program.Fail("mpo needs one of: default, lowfps, off, undo");
        }

        var undo = options[0].Equals("undo", StringComparison.OrdinalIgnoreCase);
        var mode = MpoMode.Default;
        if (!undo && !MpoSettings.TryParseMode(options[0], out mode))
        {
            return Program.Fail($"Unknown MPO mode: {options[0]} (default, lowfps, off, undo)");
        }

        if (!Environment.IsPrivilegedProcess)
        {
            Console.Error.WriteLine("error: zsets mpo changes HKLM values and needs an elevated terminal (Run as administrator).");
            return 1;
        }

        var mpo = new MpoSwitch(new Win32MpoRegistry(), new FileMpoBackupStore(BackupPath), TimeProvider.System);
        var report = undo ? mpo.Undo() : mpo.Set(mode);
        if (report is null)
        {
            Console.WriteLine("Nothing to undo: zSets has not changed the MPO values.");
            return 0;
        }

        if (report.BackupTaken)
        {
            Console.WriteLine($"Saved the values from before in {BackupPath} (zsets mpo undo puts them back).");
        }

        if (report.Changes.Count == 0)
        {
            Console.WriteLine("Already set; nothing changed.");
            return 0;
        }

        foreach (var c in report.Changes)
        {
            var before = c.Before is { } b ? b.ToString(Inv) : "absent";
            var after = c.After is { } a ? a.ToString(Inv) : "deleted";
            var result = c.Result.IsOk ? "ok" : string.Create(Inv, $"{c.Result.Status} (error {c.Result.ErrorCode})");
            Console.WriteLine($"  {MpoSettings.FullName(c.Value),-62} {before,7} -> {after,-7} {result}");
        }

        RunLog.Write($"mpo {(undo ? "undo" : mode.ToString())}: " + string.Join("; ", report.Changes.Select(c => $"{MpoSettings.Name(c.Value)} {c.Before?.ToString(Inv) ?? "absent"}->{c.After?.ToString(Inv) ?? "deleted"} {c.Result.Status}")));
        Console.WriteLine();
        Console.WriteLine("Restart Windows (or the graphics driver and DWM) for this to take effect, then check with: zsets display");
        return report.AllOk ? 0 : 1;
    }

    private static int? FindProcess(string target)
    {
        var session = ProcessLister.CurrentSessionId();
        var all = ProcessLister.Snapshot();
        if (int.TryParse(target, NumberStyles.Integer, Inv, out var id))
        {
            return all.Any(p => p.Id == id) ? id : null;
        }

        // Snapshot names carry no ".exe" (Process.ProcessName convention); match the way profiles do.
        return all.Where(p => p.SessionId == session && ProcessNamePattern.Matches(target, p.Name))
            .Select(p => (int?)p.Id)
            .FirstOrDefault();
    }

    private static string? FindPresentMon()
    {
        var candidates = new List<string> { Path.Combine(AppContext.BaseDirectory, "PresentMon.exe") };
        candidates.AddRange((Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir.Trim('"'), "PresentMon.exe")));
        return candidates.FirstOrDefault(File.Exists);
    }

    private static int RunPresentMon(string exe, int pid, int seconds, string csv)
    {
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[]
        {
            "--process_id", pid.ToString(Inv), "--timed", seconds.ToString(Inv), "--terminate_after_timed",
            "--output_file", csv, "--no_console_stats", "--stop_existing_session", "--session_name", "zSets-PresentCheck",
        })
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start) ?? throw new IOException($"Could not start {exe}.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(seconds + 30)))
        {
            process.Kill(entireProcessTree: true);
            return -1;
        }

        RunLog.Write($"presentmon pid {pid}: exit {process.ExitCode}\n{output.Result}{errors.Result}");
        return process.ExitCode;
    }
}
