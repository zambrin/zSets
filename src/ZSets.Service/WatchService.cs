using System.Reflection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.ProcessSets;
using ZSets.Core.Topology;
using ZSets.Core.Watching;
using ZSets.Win32;

namespace ZSets.Service;

/// <summary>
/// The service's main loop (ADR-0016): replays a leftover journal, starts the ETW process watcher, and on every batch
/// of process events takes a snapshot and lets <see cref="AutoApplyController"/> apply, update or restore. On stop it
/// restores everything.
/// </summary>
public sealed partial class WatchService : BackgroundService, IServiceApi
{
    /// <summary>Events are gathered for this long before a snapshot, so a burst of starts costs one pass.</summary>
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    /// <summary>A pass also runs this often without events, in case ETW dropped one.</summary>
    private static readonly TimeSpan SafetySweep = TimeSpan.FromSeconds(60);

    /// <summary>Without ETW the service falls back to a snapshot every this often (the CLI's hold interval).</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly ILogger<WatchService> _logger;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _signal = new(0, 1);
    private AutoApplyController? _controller;
    private ProcessSetController? _sets;
    private PowerCoordinator? _power;
    private readonly PowerPlanCatalog _plans = new(ServicePaths.PowerPlans);
    private readonly Win32PowerControl _powerControl = new();
    private readonly PowerPlanInstaller _installer;

    /// <summary>Largest <c>.pow</c> file <see cref="ImportPowerPlan"/> takes (exports are tens of KB).</summary>
    private const int MaxPowFileBytes = 512 * 1024;
    private CpuTopology? _topology;
    private ServiceConfig _config = new();
    private volatile string _detection = "starting";
    private int _pending;

    /// <summary>Creates the service.</summary>
    /// <param name="logger">Logger (Windows event log when running as a service).</param>
    public WatchService(ILogger<WatchService> logger)
    {
        _logger = logger;
        _installer = new PowerPlanInstaller(_powerControl);
    }

    /// <summary>Version of the running service.</summary>
    public static string Version { get; } =
        typeof(WatchService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    /// <inheritdoc />
    public ServiceStatus GetStatus()
    {
        lock (_gate)
        {
            return StatusLocked();
        }
    }

    /// <inheritdoc />
    public ServiceStatus SetProfiles(IReadOnlyList<string> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var loaded = ProfileCatalog.Load(profiles);
        foreach (var profile in loaded)
        {
            if (profile.Power.Plan is { } planName)
            {
                _plans.Get(planName);
            }
        }

        lock (_gate)
        {
            var controller = _controller ?? throw new PolicyException("The service is still starting; try again in a moment.");
            Log(controller.SetProfiles(loaded));
            _config = _config with { Profiles = [.. loaded.Select(p => p.Name)] };
            SaveConfig();
            ServiceLog.Write($"profiles set: {string.Join(", ", _config.Profiles)}");
            Emit(ServiceEventKinds.ProfilesChanged, _config.Profiles.Count == 0 ? "No games looked after" : "Looking after " + string.Join(", ", _config.Profiles));
        }

        Wake();
        return GetStatus();
    }

    /// <inheritdoc />
    public ServiceStatus SetProcessSet(ProcessSetRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ProcessSetRule.Validate(rule);
        if (rule.Power is { } planName)
        {
            _plans.Get(planName);
        }

        lock (_gate)
        {
            var (controller, sets) = Controllers();
            if (ProcessNamePattern.FirstMatch(controller.GameExecutables, rule.App) is { } game)
            {
                throw new PolicyException($"{rule.App} is the game of an enabled profile ({game}); its profile decides its cores.");
            }

            var rules = sets.Rules.Where(r => !r.IsFor(rule.App)).ToList();
            var index = sets.Rules.ToList().FindIndex(r => r.IsFor(rule.App));
            rules.Insert(index < 0 ? rules.Count : index, rule);
            ChangeRules(sets, rules, $"rule set: {rule.App} -> {rule.Cores}{(rule.Children ? "" : ", no children")}{(rule.Enabled ? "" : ", disabled")}{(rule.Power is { } p ? $", power plan {p}" : "")}");
        }

        return PassAndStatus();
    }

    /// <inheritdoc />
    public ServiceStatus RemoveProcessSet(string app)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(app);
        lock (_gate)
        {
            var (_, sets) = Controllers();
            if (!sets.Rules.Any(r => r.IsFor(app)))
            {
                throw new PolicyException($"There is no Process Sets rule for {app}.");
            }

            ChangeRules(sets, [.. sets.Rules.Where(r => !r.IsFor(app))], $"rule removed: {app}");
        }

        return PassAndStatus();
    }

    /// <inheritdoc />
    public ServiceStatus EnableProcessSet(string app, bool enabled)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(app);
        lock (_gate)
        {
            var (_, sets) = Controllers();
            if (!sets.Rules.Any(r => r.IsFor(app)))
            {
                throw new PolicyException($"There is no Process Sets rule for {app}.");
            }

            ChangeRules(sets, [.. sets.Rules.Select(r => r.IsFor(app) ? r with { Enabled = enabled } : r)], $"rule {(enabled ? "enabled" : "disabled")}: {app}");
        }

        return PassAndStatus();
    }

    /// <inheritdoc />
    public ServiceStatus PlanProcessSet(ProcessSetRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ProcessSetRule.Validate(rule);
        var processes = ProcessLister.Snapshot();
        lock (_gate)
        {
            var (controller, _) = Controllers();
            var plan = ProcessSetPlanner.Plan(_topology!, [rule], processes, controller.GameExecutables);
            var (game, gameName) = GameCores(controller);
            return StatusLocked() with { Preview = ProcessSetReport.Status(plan.Rules[0], game, gameName) };
        }
    }

    /// <inheritdoc />
    public ServiceStatus SavePowerPlan(PowerPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        lock (_gate)
        {
            _plans.Save(plan);
            ServiceLog.Write($"power plan saved: {plan.Name} ({PowerPlanText(plan)})");
            Emit(ServiceEventKinds.PowerPlansChanged, $"Saved power plan {plan.Name}", plan.Name);
        }

        // A plan in use takes its new settings on this pass.
        return PassAndStatus();
    }

    /// <inheritdoc />
    public ServiceStatus DeletePowerPlan(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (_gate)
        {
            var users = UsersOf(name);
            if (users.Count > 0)
            {
                throw new PolicyException($"Power plan {name} is in use by {string.Join(", ", users)}; change those first.");
            }

            if (_config.InstalledPowerPlans.Any(i => !i.Imported && string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new PolicyException($"Power plan {name} is installed in Windows; uninstall it first (zsets power uninstall {name}).");
            }

            if (!_plans.Delete(name))
            {
                throw new PolicyException($"There is no saved power plan named {name}.");
            }

            ServiceLog.Write($"power plan deleted: {name}");
            Emit(ServiceEventKinds.PowerPlansChanged, $"Deleted power plan {name}", name);
            return StatusLocked();
        }
    }

    /// <inheritdoc />
    public ServiceStatus InstallPowerPlan(string name, bool force)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (_gate)
        {
            var plan = _plans.Get(name);
            var existing = Installed(plan.Name);
            var outcome = _installer.Install(plan, existing, force);
            Remember(outcome.Plan);
            ServiceLog.Write($"power plan {(outcome.Updated ? "rewritten" : "installed")} in Windows: {PowerPlanInstaller.WindowsName(plan.Name)} {outcome.Plan.Scheme}" +
                (outcome.Skipped.Count > 0 ? $" · not on this PC: {string.Join(", ", outcome.Skipped)}" : string.Empty));
            Emit(ServiceEventKinds.PowerPlansChanged, $"Installed power plan {plan.Name} in Windows", plan.Name);
            return StatusLocked();
        }
    }

    /// <inheritdoc />
    public ServiceStatus UninstallPowerPlan(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (_gate)
        {
            var installed = Installed(name) ?? throw new PolicyException($"No zSets power plan named {name} is installed in Windows.");
            ServiceLog.Write(_installer.Uninstall(installed));
            _config = _config with { InstalledPowerPlans = [.. _config.InstalledPowerPlans.Where(i => i != installed)] };
            SaveConfig();
            Emit(ServiceEventKinds.PowerPlansChanged, $"Removed power plan {name} from Windows", name);
            return StatusLocked();
        }
    }

    /// <inheritdoc />
    public ServiceStatus ImportPowerPlan(byte[] data, string? name, bool installWhole)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxPowFileBytes)
        {
            throw new PolicyException($"The file is {data.Length / 1024} KB; a .pow export is far smaller (limit {MaxPowFileBytes / 1024} KB).");
        }

        if (name is not null && !PowerPlan.IsValidName(name))
        {
            throw new PolicyException($"'{name}' is not a valid plan name: use letters, digits, '-' and '_' (at most 64).");
        }

        // The service never opens a path a client names: it writes the bytes to its own folder and imports that.
        ServicePaths.EnsureHome();
        var file = Path.Combine(ServicePaths.Home, $"import-{Guid.NewGuid():N}.pow");
        File.WriteAllBytes(file, data);
        try
        {
            lock (_gate)
            {
                var report = PowFileReader.Read(_powerControl, file, name);
                if (installWhole)
                {
                    var planName = name ?? PowFileReader.PlanName(report.FileName);
                    if (Installed(planName) is not null)
                    {
                        throw new PolicyException($"A plan named {planName} is installed already; pick another name with --name.");
                    }

                    var installed = _installer.InstallWhole(file, planName);
                    Remember(installed);
                    ServiceLog.Write($"power plan file installed whole in Windows: {PowerPlanInstaller.WindowsName(planName, imported: true)} {installed.Scheme}");
                }

                return StatusLocked() with { Import = report };
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    private InstalledPowerPlan? Installed(string name) =>
        _config.InstalledPowerPlans.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));

    private void Remember(InstalledPowerPlan plan)
    {
        _config = _config with
        {
            InstalledPowerPlans = [.. _config.InstalledPowerPlans.Where(i => !string.Equals(i.Name, plan.Name, StringComparison.OrdinalIgnoreCase)), plan],
        };
        SaveConfig();
    }

    private List<InstalledPowerPlanStatus> InstalledPlansLocked()
    {
        var active = _powerControl.GetActiveScheme();
        return [.. _config.InstalledPowerPlans.Select(i => new InstalledPowerPlanStatus(
            i.Name,
            PowerPlanInstaller.WindowsName(i.Name, i.Imported),
            i.Scheme,
            _installer.Check(i),
            i.Imported,
            active.Status == ControlStatus.Ok && active.Value == i.Scheme,
            i.InstalledAtUtc))];
    }

    /// <inheritdoc />
    public ServiceStatus PauseApplying()
    {
        lock (_gate)
        {
            var controller = _controller ?? throw new PolicyException("The service is still starting; try again in a moment.");
            Log(controller.Pause());
            Log(_sets!.Pause());
            LogPower(_power!.Stop("paused"));
            _config = _config with { Paused = true };
            SaveConfig();
            ServiceLog.Write("paused");
            Emit(ServiceEventKinds.Paused, "Paused: everything undone until resumed");
            return StatusLocked();
        }
    }

    /// <inheritdoc />
    public ServiceStatus ResumeApplying()
    {
        lock (_gate)
        {
            var controller = _controller ?? throw new PolicyException("The service is still starting; try again in a moment.");
            controller.Resume();
            _sets!.Resume();
            _config = _config with { Paused = false };
            SaveConfig();
            ServiceLog.Write("resumed");
            Emit(ServiceEventKinds.Resumed, "Resumed");
        }

        Wake();
        return GetStatus();
    }

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (_controller is { } controller)
            {
                Log(controller.Stop("service stopping"));
            }

            if (_sets is { } sets)
            {
                Log(sets.Stop("service stopping"));
            }

            if (_power is { } power)
            {
                LogPower(power.Stop("service stopping"));
            }
        }

        ServiceLog.Write("service stopped");
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _signal.Dispose();
        base.Dispose();
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await WatchAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The host stops; a non-zero exit code makes the SCM restart the service, which replays the journal.
            ServiceLog.Write($"service failed: {ex}");
            Environment.ExitCode = 1;
            throw;
        }
    }

    private async Task WatchAsync(CancellationToken stoppingToken)
    {
        // Let the host finish starting (and the SCM see "running") before the first snapshot.
        await Task.Yield();
        ServicePaths.EnsureHome();
        ServiceLog.Write($"service {Version} starting · journal {ServicePaths.Journal}");

        var snapshot = TopologyReader.Capture();
        var topology = TopologyBuilder.Build(snapshot);
        _snapshot = snapshot;
        _topology = topology;
        var store = new FileJournalStore(ServicePaths.Journal);
        var processControl = new Win32ProcessControl();
        var powerControl = _powerControl;
        var power = new PowerCoordinator(powerControl, new FileJournalStore(ServicePaths.PowerJournal), TimeProvider.System, Environment.ProcessId);
        foreach (var line in power.Recover())
        {
            ServiceLog.Write(line);
        }

        // The coordinator runs every power plan (ADR-0020); the controller only undoes power entries of older builds.
        var controller = new AutoApplyController(
            topology, processControl, store, TimeProvider.System, Environment.ProcessId, IsHeldByCli, powerControl, sessionPower: false);
        var sets = new ProcessSetController(topology, processControl, new FileJournalStore(ServicePaths.ProcessSetsJournal), TimeProvider.System, Environment.ProcessId);
        if (sets.Recover() is { } recoveredSets)
        {
            ServiceLog.Write("recovered a Process Sets journal left by an earlier run:" + Environment.NewLine + ApplyReport.FormatRestore(recoveredSets));
            LogRecovered(_logger, recoveredSets.Count);
        }

        // A journal left by a killed service or a power loss is undone before anything else (ADR-0013).
        var recovered = controller.Recover();
        if (recovered is not null)
        {
            var text = ApplyReport.FormatRestore(recovered);
            ServiceLog.Write("recovered a journal left by an earlier run:" + Environment.NewLine + text);
            LogRecovered(_logger, recovered.Count);
        }

        _config = LoadConfig();
        try
        {
            controller.SetProfiles(ProfileCatalog.Load(_config.Profiles));
        }
        catch (PolicyException ex)
        {
            ServiceLog.Write($"profiles in {ServicePaths.Config} not used: {ex.Message}");
            LogBadProfiles(_logger, ex.Message);
        }

        try
        {
            sets.SetRules(_config.ProcessSets);
        }
        catch (PolicyException ex)
        {
            ServiceLog.Write($"Process Sets rules in {ServicePaths.Config} not used: {ex.Message}");
        }

        if (_config.Paused)
        {
            controller.Pause();
            sets.Pause();
        }

        lock (_gate)
        {
            _controller = controller;
            _sets = sets;
            _power = power;
        }

        using var watcher = StartWatcher();
        ServiceLog.Write($"watching ({_detection}) · profiles: {(_config.Profiles.Count == 0 ? "none" : string.Join(", ", _config.Profiles))} · Process Sets rules: {_config.ProcessSets.Count}{(_config.Paused ? " · paused" : "")}");

        while (!stoppingToken.IsCancellationRequested)
        {
            Pass();
            try
            {
                var interval = _detection == "etw" ? SafetySweep : PollInterval;
                if (await _signal.WaitAsync(interval, stoppingToken).ConfigureAwait(false))
                {
                    await Task.Delay(Debounce, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void Pass()
    {
        Interlocked.Exchange(ref _pending, 0);
        IReadOnlyList<ProcessInfo> processes;
        try
        {
            processes = ProcessLister.Snapshot();
        }
        catch (InvalidOperationException ex)
        {
            ServiceLog.Write($"process snapshot failed: {ex.Message}");
            return;
        }

        lock (_gate)
        {
            try
            {
                // Rules first: their processes are left alone by the game session (the rule wins, ADR-0019).
                var plan = _sets!.Plan(processes, _controller!.GameExecutables);
                Log(_controller.Evaluate(processes, plan.Owned));
                Log(_sets.Apply(plan, processes), "Process Sets");
                LogPower(_power!.Update(PowerRequests(plan)));
            }
            catch (PolicyException ex)
            {
                ServiceLog.Write($"planning failed: {ex.Message}");
            }
            catch (JournalException ex)
            {
                ServiceLog.Write($"journal error: {ex.Message}");
            }
        }
    }

    private ProcessEventWatcher? StartWatcher()
    {
        try
        {
            var watcher = ProcessEventWatcher.Start(_ => Wake(), ex =>
            {
                // The session was stopped from outside: fall back to polling until the service restarts.
                ServiceLog.Write($"ETW session ended: {ex.Message}; polling every {PollInterval.TotalSeconds:0} s");
                _detection = "polling";
            });
            _detection = "etw";
            return watcher;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            ServiceLog.Write($"ETW process watcher unavailable ({ex.Message}); polling every {PollInterval.TotalSeconds:0} s");
            LogNoEtw(_logger, ex.Message);
            _detection = "polling";
            return null;
        }
    }

    private void Wake()
    {
        // Many events, one pending pass.
        if (Interlocked.Exchange(ref _pending, 1) == 0)
        {
            try
            {
                _signal.Release();
            }
            catch (SemaphoreFullException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private (AutoApplyController Controller, ProcessSetController Sets) Controllers() =>
        _controller is { } c && _sets is { } s ? (c, s) : throw new PolicyException("The service is still starting; try again in a moment.");

    private void ChangeRules(ProcessSetController sets, IReadOnlyList<ProcessSetRule> rules, string message)
    {
        Log(sets.SetRules(rules), "Process Sets");
        _config = _config with { ProcessSets = rules };
        SaveConfig();
        ServiceLog.Write($"Process Sets {message}");
        Emit(ServiceEventKinds.ProcessSetsChanged, message);
    }

    /// <summary>Applies a rule change right away (the caller waits for the result) and returns the status.</summary>
    private ServiceStatus PassAndStatus()
    {
        Pass();
        return GetStatus();
    }

    private (CoreAssignment? Cores, string? Name) GameCores(AutoApplyController controller)
    {
        if (controller.Active is not { } profile || _topology is null)
        {
            return (null, null);
        }

        try
        {
            // Name the game the user sees (cs2), not the profile (cs2-inverse-game).
            var game = controller.GameProcesses.Count > 0 ? controller.GameProcesses[0].Name : profile.Name;
            return (CoreSelector.SelectGame(_topology, profile.GameCores), game);
        }
        catch (PolicyException)
        {
            return (null, null);
        }
    }

    /// <summary>
    /// Who wants a zSets power plan now, highest priority first: running apps whose rule names a plan, in rule order,
    /// then the game session (a rule wins a conflict, ADR-0020).
    /// </summary>
    private List<PowerRequest> PowerRequests(ProcessSetPlan plan)
    {
        var requests = new List<PowerRequest>();
        foreach (var result in plan.Rules)
        {
            if (result.Rule is { Enabled: true, Power: { } name } && result.Processes.Count > 0 && FindPlan(name) is { } found)
            {
                requests.Add(new PowerRequest($"app {result.Rule.App}", found));
            }
        }

        if (_controller is { Active: { Power.Mode: PowerMode.Session } profile, GameProcesses.Count: > 0 })
        {
            var found = profile.Power.Plan is { } name
                ? FindPlan(name)
                : new PowerPlan { Name = profile.Name, Settings = profile.Power.Settings };
            if (found is not null)
            {
                requests.Add(new PowerRequest($"game {profile.Name}", found));
            }
        }

        return requests;
    }

    private PowerPlan? FindPlan(string name)
    {
        try
        {
            return _plans.Find(name);
        }
        catch (PolicyException)
        {
            return null;
        }
    }

    private List<string> UsersOf(string plan)
    {
        var users = new List<string>();
        foreach (var profile in _controller?.Profiles ?? [])
        {
            if (string.Equals(profile.Power.Plan, plan, StringComparison.OrdinalIgnoreCase))
            {
                users.Add($"profile {profile.Name}");
            }
        }

        foreach (var rule in _sets?.Rules ?? [])
        {
            if (string.Equals(rule.Power, plan, StringComparison.OrdinalIgnoreCase))
            {
                users.Add($"rule {rule.App}");
            }
        }

        return users;
    }

    private static string PowerPlanText(PowerPlan plan) =>
        string.Join(", ", plan.Resolve().Select(s => $"{PowerSettings.Name(s.Id)}={s.Value}"));

    private PowerStatus PowerStatusLocked()
    {
        var power = _power;
        var applied = power?.Applied ?? MergedPower.None;
        return new PowerStatus(
            power?.Current?.SessionSchemeName,
            applied.Owners,
            [.. applied.Settings.Select(s => new PowerSettingStatus(PowerSettings.Name(s.Id), s.Value, s.Owner))],
            applied.Conflicts,
            power?.Problem);
    }

    private List<PowerPlanStatus> PowerPlansLocked()
    {
        try
        {
            return [.. _plans.All().Select(p => new PowerPlanStatus(p, PowerPlanCatalog.IsShipped(p.Name), UsersOf(p.Name)))];
        }
        catch (IOException ex)
        {
            ServiceLog.Write($"cannot list power plans: {ex.Message}");
            return [];
        }
    }

    private static void LogPower(IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            ServiceLog.Write(line);
        }
    }

    private ServiceStatus StatusLocked()
    {
        var c = _controller;
        var sets = _sets;
        var (game, gameName) = c is null ? (null, null) : GameCores(c);
        var processSets = sets is null
            ? new ProcessSetsStatus([], 0)
            : ProcessSetReport.Status(sets.Rules, sets.LastPlan, sets.JournalEntries, sets.Paused, game, gameName);
        return new ServiceStatus(
            Version,
            c?.State ?? WatchState.Idle,
            _config.Profiles,
            c?.ActiveProfile,
            [.. (c?.GameProcesses ?? []).Select(p => new ServiceProcess(p.Id, p.Name, p.SessionId))],
            c?.ActiveSinceUtc,
            c?.JournalEntries ?? 0,
            _detection,
            processSets,
            Power: PowerStatusLocked(),
            PowerPlans: PowerPlansLocked(),
            InstalledPowerPlans: InstalledPlansLocked());
    }

    private void Log(WatchUpdate update, string? source = null)
    {
        if (update.IsEmpty)
        {
            return;
        }

        if (source is not null)
        {
            foreach (var note in update.Notes)
            {
                ServiceLog.Write(note);
            }

            var changed = update.Applied.Where(o => o.Status is not (ActionStatus.ProcessExited or ActionStatus.AlreadySet)).ToList();
            if (changed.Count > 0)
            {
                ServiceLog.Write($"{source} applied:" + Environment.NewLine + ApplyReport.FormatApply(changed));
            }

            if (update.Released.Count > 0)
            {
                ServiceLog.Write($"{source} released:" + Environment.NewLine + ApplyReport.FormatRestore(update.Released));
            }

            if (update.Restored.Count > 0)
            {
                ServiceLog.Write($"{source} restored:" + Environment.NewLine + ApplyReport.FormatRestore(update.Restored));
            }

            return;
        }

        foreach (var note in update.Notes)
        {
            ServiceLog.Write(note);
        }

        if (update.Ended is { } ended)
        {
            ServiceLog.Write($"session ended: {ended}" + Environment.NewLine + ApplyReport.FormatRestore(update.Restored));
            Emit(ServiceEventKinds.Restored, $"{ended}: {update.Restored.Count} change(s) undone", ended.Split(':')[0]);
            LogEnded(_logger, ended, update.Restored.Count);
        }

        if (update.Started is { } started)
        {
            ServiceLog.Write($"session started: {started}" + Environment.NewLine + ApplyReport.FormatApply(update.Applied) + "Result: " + ApplyReport.Summary(update.Applied));
            Emit(ServiceEventKinds.Applied, ApplyReport.Summary(update.Applied), started);
            LogStarted(_logger, started, ApplyReport.Summary(update.Applied));
        }
        else if (update.Applied.Count > 0)
        {
            var shown = update.Applied.Where(o => o.Status is not (ActionStatus.ProcessExited or ActionStatus.AlreadySet)).ToList();
            if (shown.Count > 0)
            {
                ServiceLog.Write("new processes:" + Environment.NewLine + ApplyReport.FormatApply(shown));
            }
        }

        if (update.Released.Count > 0)
        {
            ServiceLog.Write("released (left its side):" + Environment.NewLine + ApplyReport.FormatRestore(update.Released));
        }
    }

    private static bool IsHeldByCli(int sessionId)
    {
        // A holding zsets apply owns Local\zSets.Apply.Stop in its session; from session 0 that is Session\<id>\....
        if (EventWaitHandle.TryOpenExisting($@"Session\{sessionId}\zSets.Apply.Stop", out var handle))
        {
            handle.Dispose();
            return true;
        }

        return false;
    }

    private static ServiceConfig LoadConfig()
    {
        try
        {
            return File.Exists(ServicePaths.Config) ? ServiceConfigJson.Deserialize(File.ReadAllText(ServicePaths.Config)) : new ServiceConfig();
        }
        catch (PolicyException ex)
        {
            ServiceLog.Write($"{ServicePaths.Config} ignored: {ex.Message}");
            return new ServiceConfig();
        }
    }

    private void SaveConfig()
    {
        var temp = ServicePaths.Config + ".tmp";
        File.WriteAllText(temp, ServiceConfigJson.Serialize(_config) + Environment.NewLine);
        File.Move(temp, ServicePaths.Config, overwrite: true);
    }

    [LoggerMessage(1, LogLevel.Information, "zSets applied profile {Profile}: {Summary}")]
    private static partial void LogStarted(ILogger logger, string profile, string summary);

    [LoggerMessage(2, LogLevel.Information, "zSets restored profile {Profile} ({Count} change(s) undone or settled)")]
    private static partial void LogEnded(ILogger logger, string profile, int count);

    [LoggerMessage(3, LogLevel.Warning, "zSets replayed a journal left by an earlier run ({Count} change(s))")]
    private static partial void LogRecovered(ILogger logger, int count);

    [LoggerMessage(4, LogLevel.Warning, "zSets profiles not used: {Message}")]
    private static partial void LogBadProfiles(ILogger logger, string message);

    [LoggerMessage(5, LogLevel.Warning, "zSets could not start ETW and polls instead: {Message}")]
    private static partial void LogNoEtw(ILogger logger, string message);
}
