using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.ProcessSets;
using ZSets.Core.Topology;
using ZSets.Core.Watching;

namespace ZSets.Core.Tests.Watching;

/// <summary>An in-memory service speaking protocol v2, for RPC and client tests.</summary>
internal sealed class FakeServiceV2 : IServiceApiV2
{
    private readonly ActivityLog _activity = new(null, TimeProvider.System);

    public event Action<EventNotification>? Changed;

    public List<string> Enabled { get; } = [];

    public Dictionary<string, Profile> Saved { get; } = [];

    public WatchState State { get; private set; } = WatchState.Idle;

    public string? LastCaller { get; private set; }

    /// <summary>Thrown by <see cref="SaveProfile"/> when set.</summary>
    public Exception? Fail { get; set; }

    /// <summary>Makes the event handlers' exceptions visible to tests.</summary>
    public int Subscribers => Changed?.GetInvocationList().Length ?? 0;

    public ServiceStatus GetStatus() => new("9.9", State, Enabled, null, [], null, 0, "etw");

    public ServiceStatus SetProfiles(IReadOnlyList<string> profiles)
    {
        Enabled.Clear();
        Enabled.AddRange(profiles);
        return Emit(ServiceEventKinds.ProfilesChanged, "profiles set");
    }

    public ServiceStatus PauseApplying()
    {
        State = WatchState.Paused;
        return Emit(ServiceEventKinds.Paused, "paused");
    }

    public ServiceStatus ResumeApplying()
    {
        State = WatchState.Idle;
        return Emit(ServiceEventKinds.Resumed, "resumed");
    }

    public ServiceStatus SetProcessSet(ProcessSetRule rule) => throw new NotSupportedException();

    public ServiceStatus RemoveProcessSet(string app) => throw new NotSupportedException();

    public ServiceStatus EnableProcessSet(string app, bool enabled) => throw new NotSupportedException();

    public ServiceStatus PlanProcessSet(ProcessSetRule rule) => throw new NotSupportedException();

    public ServiceStatus SavePowerPlan(PowerPlan plan) => throw new NotSupportedException();

    public ServiceStatus DeletePowerPlan(string name) => throw new NotSupportedException();

    public ServiceStatus InstallPowerPlan(string name, bool force) => throw new NotSupportedException();

    public ServiceStatus UninstallPowerPlan(string name) => throw new NotSupportedException();

    public ServiceStatus ImportPowerPlan(byte[] data, string? name, bool installWhole) => throw new NotSupportedException();

    public HelloResult Hello() => new("9.9", ServiceRpc.Protocol, ["events", "profiles"]);

    public TopologySnapshot GetTopology() => Fixtures.I7_14700K();

    public IReadOnlyList<ProfileSummary> ListProfiles() =>
        [.. Saved.Values.Select(p => new ProfileSummary(p.Name, "saved", p.Description, p.Executables, Enabled.Contains(p.Name), true, null))];

    public Profile GetProfile(string name) =>
        Saved.TryGetValue(name, out var p) ? p : throw new PolicyException($"No profile named {name}.");

    public ProfilePreview PlanProfile(Profile profile)
    {
        ProfileValidator.Validate(profile);
        return new ProfilePreview("plan of " + profile.Name, 3, [0x100, 0x101], []);
    }

    public IReadOnlyList<ProfileSummary> SaveProfile(Profile profile, string caller)
    {
        if (Fail is { } fail)
        {
            throw fail;
        }

        ProfileValidator.Validate(profile);
        LastCaller = caller;
        Saved[profile.Name] = profile;
        Emit(ServiceEventKinds.ProfileSaved, "saved", profile.Name);
        return ListProfiles();
    }

    public IReadOnlyList<ProfileSummary> DeleteProfile(string name, string caller)
    {
        if (!Saved.Remove(name))
        {
            throw new PolicyException($"No saved profile named {name}.");
        }

        Emit(ServiceEventKinds.ProfileDeleted, "deleted", name);
        return ListProfiles();
    }

    public ServiceStatus RestoreNow() => Emit(ServiceEventKinds.Restored, "restored on request");

    public ActivityPage GetActivity(long since) => new(_activity.Since(since));

    public DiagnosticsResult ExportDiagnostics() => new("diag.zip", [0x50, 0x4b, 3, 4]);

    private ServiceStatus Emit(string kind, string message, string? profile = null)
    {
        var e = _activity.Add(kind, message, profile);
        var status = GetStatus();
        Changed?.Invoke(new EventNotification(e, status));
        return status;
    }
}
