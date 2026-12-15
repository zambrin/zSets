using ZSets.Core.Policies;
using ZSets.Core.Topology;

namespace ZSets.Core.Watching;

/// <summary>What <c>hello</c> returns (pipe protocol v2, ADR-0017).</summary>
/// <param name="ServiceVersion">Version of the service.</param>
/// <param name="Protocol">Highest protocol version the service speaks.</param>
/// <param name="Capabilities">Feature groups the service offers, such as <c>events</c> or <c>profiles</c>.</param>
public sealed record HelloResult(string ServiceVersion, int Protocol, IReadOnlyList<string> Capabilities);

/// <summary>One thing that happened in the service, for the app's Activity page and its notifications.</summary>
/// <param name="Seq">Increasing number; <c>getActivity</c> returns the events after a given one.</param>
/// <param name="Kind">One of <see cref="ServiceEventKinds"/>.</param>
/// <param name="At">When it happened (UTC).</param>
/// <param name="Profile">The profile, app or plan it is about, or null.</param>
/// <param name="Message">One or more lines in plain words.</param>
public sealed record ServiceEvent(long Seq, string Kind, DateTimeOffset At, string? Profile, string Message);

/// <summary>The kinds of <see cref="ServiceEvent"/>.</summary>
public static class ServiceEventKinds
{
    /// <summary>A game session started, or new processes joined it.</summary>
    public const string Applied = "applied";

    /// <summary>A game session ended and its changes were undone.</summary>
    public const string Restored = "restored";

    /// <summary>The user paused zSets.</summary>
    public const string Paused = "paused";

    /// <summary>The user resumed zSets.</summary>
    public const string Resumed = "resumed";

    /// <summary>The enabled profiles changed.</summary>
    public const string ProfilesChanged = "profilesChanged";

    /// <summary>A profile was saved.</summary>
    public const string ProfileSaved = "profileSaved";

    /// <summary>A saved profile was deleted.</summary>
    public const string ProfileDeleted = "profileDeleted";

    /// <summary>A Process Sets rule changed or applied.</summary>
    public const string ProcessSetsChanged = "processSetsChanged";

    /// <summary>A zSets power plan changed, or was installed or removed.</summary>
    public const string PowerPlansChanged = "powerPlansChanged";

    /// <summary>Something went wrong.</summary>
    public const string Problem = "problem";
}

/// <summary>The <c>event</c> notification pushed to subscribers: what happened and the status after it.</summary>
/// <param name="Event">What happened.</param>
/// <param name="Status">The status after it.</param>
public sealed record EventNotification(ServiceEvent Event, ServiceStatus Status);

/// <summary>A profile as <c>listProfiles</c> reports it.</summary>
/// <param name="Name">Name.</param>
/// <param name="Source"><c>shipped</c> or <c>saved</c>.</param>
/// <param name="Description">Description, or null.</param>
/// <param name="Executables">The game's executables.</param>
/// <param name="Enabled">True when the service looks after this game now.</param>
/// <param name="Fits">True when the profile fits this CPU.</param>
/// <param name="Problem">Why it does not fit or does not load, or null.</param>
public sealed record ProfileSummary(
    string Name, string Source, string? Description, IReadOnlyList<string> Executables, bool Enabled, bool Fits, string? Problem);

/// <summary>What <c>planProfile</c> returns: a dry run against the running processes.</summary>
/// <param name="Text">The plan as <c>zsets plan</c> prints it.</param>
/// <param name="Processes">Processes that would be changed.</param>
/// <param name="GameCpuSetIds">CPU Set IDs for the game.</param>
/// <param name="BackgroundCpuSetIds">CPU Set IDs for the background, empty when it is left alone.</param>
public sealed record ProfilePreview(string Text, int Processes, IReadOnlyList<uint> GameCpuSetIds, IReadOnlyList<uint> BackgroundCpuSetIds);

/// <summary>What <c>getActivity</c> returns.</summary>
/// <param name="Events">Events after the requested one, oldest first.</param>
public sealed record ActivityPage(IReadOnlyList<ServiceEvent> Events);

/// <summary>What <c>exportDiagnostics</c> returns: a zip the app saves where the user wants it.</summary>
/// <param name="FileName">Suggested file name.</param>
/// <param name="Data">The zip.</param>
public sealed record DiagnosticsResult(string FileName, byte[] Data);

/// <summary>The methods pipe protocol v2 adds (ADR-0017). The service implements both interfaces.</summary>
public interface IServiceApiV2 : IServiceApi
{
    /// <summary>Raised after every change, with what happened and the status after it.</summary>
    event Action<EventNotification>? Changed;

    /// <summary>Says which protocol and features the service has.</summary>
    /// <returns>The answer.</returns>
    HelloResult Hello();

    /// <summary>The CPU as the service read it at start.</summary>
    /// <returns>The snapshot (as <c>zsets topology --json</c>).</returns>
    TopologySnapshot GetTopology();

    /// <summary>Shipped and saved profiles.</summary>
    /// <returns>Every profile, saved ones first.</returns>
    IReadOnlyList<ProfileSummary> ListProfiles();

    /// <summary>Loads one profile by name.</summary>
    /// <param name="name">Name.</param>
    /// <returns>The profile.</returns>
    /// <exception cref="PolicyException">No such profile.</exception>
    Profile GetProfile(string name);

    /// <summary>Dry run of a profile against the running processes; changes nothing.</summary>
    /// <param name="profile">The profile.</param>
    /// <returns>The preview.</returns>
    /// <exception cref="PolicyException">The profile is invalid or does not fit.</exception>
    ProfilePreview PlanProfile(Profile profile);

    /// <summary>Validates and saves a profile; an enabled one is used from the next pass.</summary>
    /// <param name="profile">The profile.</param>
    /// <param name="caller">Who asked (account name), for the log.</param>
    /// <returns>The list after the save.</returns>
    /// <exception cref="PolicyException">The profile is refused.</exception>
    IReadOnlyList<ProfileSummary> SaveProfile(Profile profile, string caller);

    /// <summary>Deletes a saved profile that is not enabled.</summary>
    /// <param name="name">Name.</param>
    /// <param name="caller">Who asked, for the log.</param>
    /// <returns>The list after the delete.</returns>
    /// <exception cref="PolicyException">Shipped, enabled or missing.</exception>
    IReadOnlyList<ProfileSummary> DeleteProfile(string name, string caller);

    /// <summary>
    /// Undoes the running game session now, without the sticky pause; the same game processes are left alone until they
    /// exit. Process Sets rules are always-on and stay applied.
    /// </summary>
    /// <returns>The status.</returns>
    ServiceStatus RestoreNow();

    /// <summary>Events after <paramref name="since"/>.</summary>
    /// <param name="since">Sequence number of the last event the caller has, 0 for all.</param>
    /// <returns>At most 500 events.</returns>
    ActivityPage GetActivity(long since);

    /// <summary>Builds the diagnostics zip.</summary>
    /// <returns>The zip.</returns>
    DiagnosticsResult ExportDiagnostics();
}
