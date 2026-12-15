using System.IO.Compression;
using ZSets.Core.Policies;
using ZSets.Core.Topology;
using ZSets.Core.Watching;
using ZSets.Win32;

namespace ZSets.Service;

/// <summary>Pipe protocol v2 (ADR-0017): what the app needs on top of the v1 methods.</summary>
public sealed partial class WatchService : IServiceApiV2
{
    private const int MaxLogBytesInDiagnostics = 2 * 1024 * 1024;

    private readonly ActivityLog _activity = new(ServicePaths.Activity, TimeProvider.System);
    private readonly ProfileStore _store = new(ServicePaths.Profiles);
    private TopologySnapshot? _snapshot;

    /// <inheritdoc />
    public event Action<EventNotification>? Changed;

    /// <inheritdoc />
    public HelloResult Hello() =>
        new(Version, ServiceRpc.Protocol, ["events", "profiles", "activity", "processSets", "powerPlans", "diagnostics"]);

    /// <inheritdoc />
    public TopologySnapshot GetTopology() =>
        _snapshot ?? throw new PolicyException("The service is still starting; try again in a moment.");

    /// <inheritdoc />
    public IReadOnlyList<ProfileSummary> ListProfiles()
    {
        lock (_gate)
        {
            return ProfilesLocked();
        }
    }

    /// <inheritdoc />
    public Profile GetProfile(string name) => ProfileCatalog.Load(name);

    /// <inheritdoc />
    public ProfilePreview PlanProfile(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var processes = ProcessLister.Snapshot();
        var topology = _topology ?? throw new PolicyException("The service is still starting; try again in a moment.");
        var session = processes.FirstOrDefault(p => p.SessionId != 0 && string.Equals(p.Name, "explorer.exe", StringComparison.OrdinalIgnoreCase))?.SessionId ?? 1;
        var plan = PolicyEngine.Plan(topology, profile, processes, session);
        return new ProfilePreview(
            PlanReport.Format(plan),
            plan.Actions.Select(a => a.Process.Id).Distinct().Count(),
            plan.Game.CpuSetIds,
            plan.Background?.CpuSetIds ?? []);
    }

    /// <inheritdoc />
    public IReadOnlyList<ProfileSummary> SaveProfile(Profile profile, string caller)
    {
        ArgumentNullException.ThrowIfNull(profile);
        bool enabled;
        lock (_gate)
        {
            // The topology check refuses a profile that does not fit before anything is written.
            _store.Save(profile, _plans, _topology ?? throw new PolicyException("The service is still starting; try again in a moment."));
            ServiceLog.Write($"profile saved by {caller}: {profile.Name} ({profile.Policy}, {string.Join(", ", profile.Executables)})");
            Emit(ServiceEventKinds.ProfileSaved, $"Saved {profile.Name}", profile.Name);
            enabled = _config.Profiles.Contains(profile.Name, StringComparer.OrdinalIgnoreCase);
        }

        if (enabled)
        {
            // Reload the enabled profiles so the new version is used from the next pass.
            SetProfiles(_config.Profiles);
        }

        return ListProfiles();
    }

    /// <inheritdoc />
    public IReadOnlyList<ProfileSummary> DeleteProfile(string name, string caller)
    {
        lock (_gate)
        {
            if (_config.Profiles.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                throw new PolicyException($"{name} is in use; turn it off before deleting it.");
            }

            _store.Delete(name);
            ServiceLog.Write($"profile deleted by {caller}: {name}");
            Emit(ServiceEventKinds.ProfileDeleted, $"Deleted {name}", name);
            return ProfilesLocked();
        }
    }

    /// <inheritdoc />
    public ServiceStatus RestoreNow()
    {
        lock (_gate)
        {
            var controller = _controller ?? throw new PolicyException("The service is still starting; try again in a moment.");
            // Only the game session: Process Sets rules are "always" rules and keep their cores and power plans.
            Log(controller.RestoreNow());
            LogPower(_power!.Update(PowerRequests(_sets!.LastPlan)));
            ServiceLog.Write("restored on request");
            return StatusLocked();
        }
    }

    /// <inheritdoc />
    public ActivityPage GetActivity(long since) => new(_activity.Since(since));

    /// <inheritdoc />
    public DiagnosticsResult ExportDiagnostics()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddText(zip, "version.txt", $"zSets service {Version}\nOS: {Environment.OSVersion.VersionString}\nCaptured (UTC): {DateTime.UtcNow:O}\n");
            AddText(zip, "status.json", ServiceRpc.StatusJson(GetStatus()));
            if (_snapshot is { } snapshot)
            {
                AddText(zip, "topology.json", TopologyJson.Serialize(snapshot));
            }

            foreach (var file in new[] { ServicePaths.Config, ServicePaths.Journal, ServicePaths.ProcessSetsJournal, ServicePaths.PowerJournal, ServicePaths.Activity })
            {
                AddFile(zip, file, Path.GetFileName(file));
            }

            foreach (var name in _store.Names())
            {
                AddFile(zip, Path.Combine(ServicePaths.Profiles, name + ".json"), "profiles/" + name + ".json");
            }

            if (Directory.Exists(ServicePaths.Logs))
            {
                foreach (var log in Directory.EnumerateFiles(ServicePaths.Logs, "service-*.log").Order().TakeLast(7))
                {
                    AddFile(zip, log, "logs/" + Path.GetFileName(log), MaxLogBytesInDiagnostics);
                }
            }
        }

        return new DiagnosticsResult($"zsets-service-diag-{DateTime.UtcNow:yyyyMMdd-HHmmss}Z.zip", buffer.ToArray());
    }

    private List<ProfileSummary> ProfilesLocked()
    {
        var result = new List<ProfileSummary>();
        foreach (var (name, source) in _store.Names().Select(n => (n, "saved"))
            .Concat(BuiltInProfiles.Names.Where(n => !_store.Names().Contains(n, StringComparer.OrdinalIgnoreCase)).Select(n => (n, "shipped"))))
        {
            var enabled = _config.Profiles.Contains(name, StringComparer.OrdinalIgnoreCase);
            try
            {
                var profile = ProfileCatalog.Load(name);
                string? problem = null;
                if (_topology is { } topology)
                {
                    try
                    {
                        CoreSelector.SelectGame(topology, profile.GameCores);
                    }
                    catch (PolicyException ex)
                    {
                        problem = ex.Message;
                    }
                }

                result.Add(new ProfileSummary(name, source, profile.Description, profile.Executables, enabled, problem is null, problem));
            }
            catch (PolicyException ex)
            {
                result.Add(new ProfileSummary(name, source, null, [], enabled, false, ex.Message));
            }
        }

        return result;
    }

    /// <summary>Records an event and tells the subscribers, with the status after it.</summary>
    private void Emit(string kind, string message, string? profile = null)
    {
        var e = _activity.Add(kind, message, profile);
        if (Changed is not { } changed)
        {
            return;
        }

        ServiceStatus status;
        lock (_gate)
        {
            status = StatusLocked();
        }

        changed(new EventNotification(e, status));
    }

    private static void AddText(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(text);
    }

    private static void AddFile(ZipArchive zip, string path, string name, int maxBytes = int.MaxValue)
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (source.Length > maxBytes)
            {
                source.Seek(-maxBytes, SeekOrigin.End);
            }

            using var target = zip.CreateEntry(name).Open();
            source.CopyTo(target);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
