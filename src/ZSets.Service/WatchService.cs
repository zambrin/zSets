using System.Reflection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ZSets.Core.Applying;
using ZSets.Core.Policies;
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
    private ServiceConfig _config = new();
    private volatile string _detection = "starting";
    private int _pending;

    /// <summary>Creates the service.</summary>
    /// <param name="logger">Logger (Windows event log when running as a service).</param>
    public WatchService(ILogger<WatchService> logger) => _logger = logger;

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
        lock (_gate)
        {
            var controller = _controller ?? throw new PolicyException("The service is still starting; try again in a moment.");
            Log(controller.SetProfiles(loaded));
            _config = _config with { Profiles = [.. loaded.Select(p => p.Name)] };
            SaveConfig();
            ServiceLog.Write($"profiles set: {string.Join(", ", _config.Profiles)}");
        }

        Wake();
        return GetStatus();
    }

    /// <inheritdoc />
    public ServiceStatus PauseApplying()
    {
        lock (_gate)
        {
            var controller = _controller ?? throw new PolicyException("The service is still starting; try again in a moment.");
            Log(controller.Pause());
            _config = _config with { Paused = true };
            SaveConfig();
            ServiceLog.Write("paused");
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
            _config = _config with { Paused = false };
            SaveConfig();
            ServiceLog.Write("resumed");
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

        var topology = TopologyBuilder.Build(TopologyReader.Capture());
        var store = new FileJournalStore(ServicePaths.Journal);
        var controller = new AutoApplyController(topology, new Win32ProcessControl(), store, TimeProvider.System, Environment.ProcessId, IsHeldByCli, new Win32PowerControl());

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

        if (_config.Paused)
        {
            controller.Pause();
        }

        lock (_gate)
        {
            _controller = controller;
        }

        using var watcher = StartWatcher();
        ServiceLog.Write($"watching ({_detection}) · profiles: {(_config.Profiles.Count == 0 ? "none" : string.Join(", ", _config.Profiles))}{(_config.Paused ? " · paused" : "")}");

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
                Log(_controller!.Evaluate(processes));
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

    private ServiceStatus StatusLocked()
    {
        var c = _controller;
        return new ServiceStatus(
            Version,
            c?.State ?? WatchState.Idle,
            _config.Profiles,
            c?.ActiveProfile,
            [.. (c?.GameProcesses ?? []).Select(p => new ServiceProcess(p.Id, p.Name, p.SessionId))],
            c?.ActiveSinceUtc,
            c?.JournalEntries ?? 0,
            _detection);
    }

    private void Log(WatchUpdate update)
    {
        if (update.IsEmpty)
        {
            return;
        }

        foreach (var note in update.Notes)
        {
            ServiceLog.Write(note);
        }

        if (update.Ended is { } ended)
        {
            ServiceLog.Write($"session ended: {ended}" + Environment.NewLine + ApplyReport.FormatRestore(update.Restored));
            LogEnded(_logger, ended, update.Restored.Count);
        }

        if (update.Started is { } started)
        {
            ServiceLog.Write($"session started: {started}" + Environment.NewLine + ApplyReport.FormatApply(update.Applied) + "Result: " + ApplyReport.Summary(update.Applied));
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
