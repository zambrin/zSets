using System.ComponentModel;
using System.Globalization;
using System.IO.Pipes;
using System.ServiceProcess;
using System.Text;
using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.Watching;
using ZSets.Service;
using ZSets.Win32;

namespace ZSets.Cli;

/// <summary><c>zsets service ...</c>: install, control and query the zSets Windows service (ADR-0016).</summary>
internal static class ServiceCommand
{
    private const string DisplayName = "zSets";
    private const string Description =
        "Applies zSets CPU Sets profiles when a configured game starts and restores everything when it exits. " +
        "Uses documented user-mode APIs only; stopping the service undoes every change.";

    private static readonly TimeSpan ScmTimeout = TimeSpan.FromSeconds(30);
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Run(string[] args)
    {
        try
        {
            return args switch
            {
                ["run"] => ServiceHost.Run(),
                ["install", .. var profiles] => Install(profiles),
                ["uninstall", .. var options] => Uninstall(options),
                ["start"] => Start(),
                ["stop"] => Stop(),
                ["status"] => Status(),
                ["use", .. var profiles] when profiles.Length > 0 => Use(profiles),
                ["pause"] => Print(Call("pause")),
                ["resume"] => Print(Call("resume")),
                ["restore"] => Restore(),
                _ => Program.Fail($"Unknown service command: {string.Join(' ', args)}. See: zsets --help"),
            };
        }
        catch (ServiceRpcException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
        catch (System.ServiceProcess.TimeoutException ex)
        {
            Console.Error.WriteLine($"error: the zSets service did not answer the Service Control Manager in time ({ex.Message}). See {ServicePaths.Logs}.");
            return 1;
        }
        catch (InvalidOperationException ex) when (ex.InnerException is Win32Exception)
        {
            // ServiceController wraps SCM errors.
            Console.Error.WriteLine($"error: {ex.Message} ({ex.InnerException.Message})");
            return 1;
        }
    }

    /// <summary>
    /// Refuses <c>zsets apply</c> while the service is applying a profile: two zSets steering the same processes would
    /// undo each other's changes. Returns null when apply may go ahead.
    /// </summary>
    /// <param name="options">The apply options.</param>
    /// <returns>An exit code, or null.</returns>
    public static int? GuardApply(string[] options)
    {
        if (options.Contains("--dry-run") || TryCall("getStatus") is not { } status)
        {
            return null;
        }

        if (status.State == WatchState.Active)
        {
            Console.Error.WriteLine(
                $"error: the zSets service is applying profile {status.ActiveProfile}. Pause it first with zsets service pause (zsets service resume afterwards).");
            return 1;
        }

        if (status.ProcessSets is { JournalEntries: > 0 } sets)
        {
            Console.Error.WriteLine(
                $"error: the zSets service has Process Sets rules applied ({sets.JournalEntries} change(s)). Pause it first with zsets service pause (zsets service resume afterwards).");
            return 1;
        }

        if (status.Power is { SessionPlan: { } plan })
        {
            Console.Error.WriteLine(
                $"error: the zSets service runs the power plan {plan}. Pause it first with zsets service pause (zsets service resume afterwards).");
            return 1;
        }

        return null;
    }

    private static int Install(string[] profiles)
    {
        if (!RequireElevation("install"))
        {
            return 1;
        }

        // Validate before touching anything.
        if (profiles.Length > 0)
        {
            ProfileCatalog.Load(profiles);
        }

        var source = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot find zsets.exe.");
        var target = Path.Combine(ServicePaths.InstallFolder, "zsets.exe");
        var exists = ServiceInstaller.Exists(ServicePaths.ServiceName);
        if (exists)
        {
            StopIfRunning();
        }

        // The service runs as LocalSystem: its executable must live where only administrators can write.
        Directory.CreateDirectory(ServicePaths.InstallFolder);
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(source, target, overwrite: true);
        }

        ServicePaths.EnsureHome();
        if (profiles.Length > 0 || !File.Exists(ServicePaths.Config))
        {
            var config = File.Exists(ServicePaths.Config) ? ServiceConfigJson.Deserialize(File.ReadAllText(ServicePaths.Config)) : new ServiceConfig();
            config = config with { Profiles = profiles.Length > 0 ? profiles : config.Profiles };
            File.WriteAllText(ServicePaths.Config, ServiceConfigJson.Serialize(config) + Environment.NewLine);
        }

        if (!exists)
        {
            ServiceInstaller.Install(ServicePaths.ServiceName, DisplayName, Description, $"\"{target}\" service run");
        }

        using (var service = new ServiceController(ServicePaths.ServiceName))
        {
            service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, ScmTimeout);
        }

        Console.WriteLine(exists ? $"Updated and restarted the zSets service ({target})." : $"Installed and started the zSets service ({target}).");
        Console.WriteLine($"State, journal and logs: {ServicePaths.Home}");
        WaitForPipe();
        return Status();
    }

    private static int Uninstall(string[] options)
    {
        bool? removePlans = options switch
        {
            [] => null,
            ["--remove-plans"] => true,
            ["--keep-plans"] => false,
            _ => default(bool?),
        };
        if (options.Length > 0 && removePlans is null)
        {
            return Program.Fail($"Unknown option for service uninstall: {string.Join(' ', options)} (use --remove-plans or --keep-plans)");
        }

        if (!RequireElevation("uninstall"))
        {
            return 1;
        }

        if (!ServiceInstaller.Exists(ServicePaths.ServiceName))
        {
            Console.WriteLine("The zSets service is not installed.");
            return 0;
        }

        StopIfRunning();
        RemoveInstalledPlans(removePlans);
        ServiceInstaller.Uninstall(ServicePaths.ServiceName);
        var target = Path.Combine(ServicePaths.InstallFolder, "zsets.exe");
        try
        {
            File.Delete(target);
            Directory.Delete(ServicePaths.InstallFolder);
        }
        catch (IOException)
        {
            Console.WriteLine($"Leave-behind: {ServicePaths.InstallFolder} could not be removed (in use); delete it later.");
        }
        catch (UnauthorizedAccessException)
        {
            Console.WriteLine($"Leave-behind: {ServicePaths.InstallFolder} could not be removed (in use); delete it later.");
        }

        Console.WriteLine("Removed the zSets service. Its settings and logs stay in " + ServicePaths.Home + ".");
        return 0;
    }

    /// <summary>
    /// Offers to take away the zSets plans installed into Windows (ADR-0020): asks when run interactively, follows
    /// <c>--remove-plans</c> / <c>--keep-plans</c> otherwise, and keeps them when neither is possible.
    /// </summary>
    private static void RemoveInstalledPlans(bool? remove)
    {
        ServiceConfig config;
        try
        {
            config = File.Exists(ServicePaths.Config) ? ServiceConfigJson.Deserialize(File.ReadAllText(ServicePaths.Config)) : new ServiceConfig();
        }
        catch (PolicyException ex)
        {
            Console.WriteLine($"Cannot read {ServicePaths.Config} ({ex.Message}); installed power plans, if any, stay in Windows.");
            return;
        }

        if (config.InstalledPowerPlans.Count == 0)
        {
            return;
        }

        var names = string.Join(", ", config.InstalledPowerPlans.Select(i => $"'{PowerPlanInstaller.WindowsName(i.Name, i.Imported)}'"));
        if (remove is null && !Console.IsInputRedirected)
        {
            Console.Write($"Remove the zSets power plans installed in Windows ({names})? [y/N] ");
            remove = Console.ReadLine()?.Trim() is "y" or "Y" or "yes";
        }

        if (remove != true)
        {
            Console.WriteLine($"Kept in Windows: {names}. Delete them later in Control Panel or with powercfg /delete <guid>.");
            return;
        }

        var installer = new PowerPlanInstaller(new Win32PowerControl());
        var left = new List<InstalledPowerPlan>();
        foreach (var plan in config.InstalledPowerPlans)
        {
            try
            {
                Console.WriteLine(installer.Uninstall(plan));
            }
            catch (PolicyException ex)
            {
                Console.WriteLine($"Could not remove '{PowerPlanInstaller.WindowsName(plan.Name, plan.Imported)}': {ex.Message}");
                left.Add(plan);
            }
        }

        File.WriteAllText(ServicePaths.Config, ServiceConfigJson.Serialize(config with { InstalledPowerPlans = left }) + Environment.NewLine);
    }

    private static int Start()
    {
        using var service = new ServiceController(ServicePaths.ServiceName);
        if (service.Status != ServiceControllerStatus.Running)
        {
            service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, ScmTimeout);
        }

        WaitForPipe();
        return Status();
    }

    private static int Stop()
    {
        StopIfRunning();
        Console.WriteLine("The zSets service is stopped; it restored everything it had applied.");
        return 0;
    }

    private static int Status()
    {
        if (!ServiceInstaller.Exists(ServicePaths.ServiceName))
        {
            Console.WriteLine("The zSets service is not installed. Install it with: zsets service install <profile> (elevated)");
            return 0;
        }

        using (var service = new ServiceController(ServicePaths.ServiceName))
        {
            Console.WriteLine($"Service     {service.Status}");
            if (service.Status != ServiceControllerStatus.Running)
            {
                return 0;
            }
        }

        return Print(Call("getStatus"));
    }

    private static int Use(string[] profiles)
    {
        var names = profiles is ["--none"] ? [] : profiles;
        return Print(Call("setProfiles", names));
    }

    private static int Restore()
    {
        if (!RequireElevation("restore"))
        {
            return 1;
        }

        if (TryCall("getStatus") is not null)
        {
            return Program.Fail("The zSets service is running and owns its journal. Use zsets service pause or zsets service stop.");
        }

        var left = 0;
        var found = false;
        foreach (var path in new[] { ServicePaths.Journal, ServicePaths.ProcessSetsJournal, ServicePaths.PowerJournal })
        {
            var journal = JournalSession.Open(new FileJournalStore(path));
            if (journal is null)
            {
                continue;
            }

            found = true;
            Console.WriteLine($"Restoring {journal.Entries.Count} change(s) recorded by the service ({journal.Profile})...");
            var outcomes = Restorer.Restore(new Win32ProcessControl(), journal, new Win32PowerControl());
            Console.Write(ApplyReport.FormatRestore(outcomes));
            left += journal.Entries.Count;
        }

        if (!found)
        {
            Console.WriteLine("Nothing to restore: the service journals are empty.");
        }

        return left == 0 ? 0 : 3;
    }

    private static int Print(ServiceStatus status)
    {
        Console.WriteLine($"Version     {status.Version}");
        Console.WriteLine($"State       {status.State}");
        Console.WriteLine($"Detection   {status.Detection}");
        Console.WriteLine($"Profiles    {(status.Profiles.Count == 0 ? "(none: use zsets service use <profile>)" : string.Join(", ", status.Profiles))}");
        if (status.ActiveProfile is { } active)
        {
            var since = status.ActiveSinceUtc is { } t ? t.ToLocalTime().ToString("HH:mm:ss", Inv) : "?";
            Console.WriteLine($"Applied     {active} since {since}");
            Console.WriteLine($"Game        {string.Join(", ", status.GameProcesses.Select(p => $"{p.Name} ({p.Id})"))}");
            Console.WriteLine($"Journal     {status.JournalEntries} change(s)");
        }

        if (status.ProcessSets is { Rules.Count: > 0 } sets)
        {
            var owned = sets.Rules.Sum(r => r.Processes.Count);
            Console.WriteLine($"Sets        {sets.Rules.Count} rule(s), {owned} process(es) on chosen cores, {sets.JournalEntries} change(s) (zsets sets)");
        }

        if (status.Power is { } power && (power.SessionPlan is not null || power.Problem is not null))
        {
            Console.WriteLine(power.SessionPlan is { } plan
                ? $"Power       {plan}: {string.Join(", ", power.Settings.Select(s => $"{s.Setting}={s.Value}"))}"
                : $"Power       not changed: {power.Problem}");
            foreach (var conflict in power.Conflicts)
            {
                Console.WriteLine($"            conflict: {conflict}");
            }
        }

        return 0;
    }

    private static ServiceStatus Call(string method, IReadOnlyList<string>? profiles = null) =>
        TryCall(method, profiles, throwIfDown: true)!;

    private static ServiceStatus? TryCall(string method, IReadOnlyList<string>? profiles = null, bool throwIfDown = false) =>
        TrySend(ServiceRpc.Request(1, method, profiles), throwIfDown);

    /// <summary>Sends one request line to the service and reads the status it answers with.</summary>
    /// <param name="request">The request line, from <see cref="ServiceRpc"/>.</param>
    /// <returns>The status.</returns>
    /// <exception cref="ServiceRpcException">The service is down, refused the call or answered badly.</exception>
    internal static ServiceStatus Send(string request) => TrySend(request, throwIfDown: true)!;

    private static ServiceStatus? TrySend(string request, bool throwIfDown)
    {
        using var pipe = new NamedPipeClientStream(".", ServiceRpc.PipeName, PipeDirection.InOut);
        try
        {
            pipe.Connect(TimeSpan.FromSeconds(2));
        }
        catch (System.TimeoutException) when (!throwIfDown)
        {
            return null;
        }
        catch (System.TimeoutException ex)
        {
            throw new ServiceRpcException("The zSets service is not running (or not installed). Start it with: zsets service start", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new ServiceRpcException("Access to the zSets service was denied: only users signed in at this PC can talk to it.", ex);
        }

        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
        writer.WriteLine(request);
        return ServiceRpc.ReadResponse(reader.ReadLine());
    }

    private static void StopIfRunning()
    {
        using var service = new ServiceController(ServicePaths.ServiceName);
        if (service.Status is ServiceControllerStatus.Stopped)
        {
            return;
        }

        if (service.Status is not ServiceControllerStatus.StopPending)
        {
            service.Stop();
        }

        service.WaitForStatus(ServiceControllerStatus.Stopped, ScmTimeout);
    }

    private static void WaitForPipe()
    {
        for (var i = 0; i < 20 && TryCall("getStatus") is null; i++)
        {
            Thread.Sleep(250);
        }
    }

    private static bool RequireElevation(string what)
    {
        if (Environment.IsPrivilegedProcess)
        {
            return true;
        }

        Console.Error.WriteLine($"error: zsets service {what} needs an elevated terminal (Run as administrator).");
        return false;
    }
}
