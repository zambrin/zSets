using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.ProcessSets;
using ZSets.Core.Topology;
using ZSets.Core.Watching;

namespace ZSets.Client;

/// <summary>What the app needs from <see cref="ZSetsClient"/>; view models depend on this so tests can fake the service.</summary>
public interface IZSetsClient : IAsyncDisposable
{
    /// <summary>Raised when <see cref="State"/> changes.</summary>
    event EventHandler<ConnectionState>? ConnectionChanged;

    /// <summary>
    /// Raised for every event the service pushes, and with a synthetic one (kind <c>connected</c>) after each
    /// (re)connect. A service older than protocol v2 gives a synthetic <c>status</c> event every 5 s instead.
    /// </summary>
    event EventHandler<EventNotification>? EventReceived;

    /// <summary>Whether the service is reachable now.</summary>
    ConnectionState State { get; }

    /// <summary>What <c>hello</c> answered on the last connect, or null.</summary>
    HelloResult? Hello { get; }

    /// <summary>The newest status, or null before the first connect.</summary>
    ServiceStatus? Status { get; }

    /// <summary>Starts the event loop; calls work without it.</summary>
    void Start();

    /// <summary>Reads the status.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> GetStatusAsync(CancellationToken ct = default);

    /// <summary>Replaces the enabled profiles.</summary>
    /// <param name="profiles">Names, in priority order.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> SetProfilesAsync(IReadOnlyList<string> profiles, CancellationToken ct = default);

    /// <summary>Pauses: undoes everything until resumed.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> PauseAsync(CancellationToken ct = default);

    /// <summary>Resumes.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> ResumeAsync(CancellationToken ct = default);

    /// <summary>Undoes the running session now, without the sticky pause.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> RestoreNowAsync(CancellationToken ct = default);

    /// <summary>The CPU as the service read it.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The snapshot.</returns>
    Task<TopologySnapshot> GetTopologyAsync(CancellationToken ct = default);

    /// <summary>Shipped and saved profiles.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The list.</returns>
    Task<IReadOnlyList<ProfileSummary>> ListProfilesAsync(CancellationToken ct = default);

    /// <summary>Loads a profile.</summary>
    /// <param name="name">Name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The profile.</returns>
    Task<Profile> GetProfileAsync(string name, CancellationToken ct = default);

    /// <summary>Dry run of a profile.</summary>
    /// <param name="profile">The profile.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The preview.</returns>
    Task<ProfilePreview> PlanProfileAsync(Profile profile, CancellationToken ct = default);

    /// <summary>Saves a profile.</summary>
    /// <param name="profile">The profile.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The list after the save.</returns>
    Task<IReadOnlyList<ProfileSummary>> SaveProfileAsync(Profile profile, CancellationToken ct = default);

    /// <summary>Deletes a saved profile.</summary>
    /// <param name="name">Name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The list after the delete.</returns>
    Task<IReadOnlyList<ProfileSummary>> DeleteProfileAsync(string name, CancellationToken ct = default);

    /// <summary>Events after a sequence number.</summary>
    /// <param name="since">The newest event the caller has, 0 for all.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The events.</returns>
    Task<ActivityPage> GetActivityAsync(long since = 0, CancellationToken ct = default);

    /// <summary>The service's diagnostics zip.</summary>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The zip.</returns>
    Task<DiagnosticsResult> ExportDiagnosticsAsync(CancellationToken ct = default);

    /// <summary>Adds or replaces a Process Sets rule.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> SetProcessSetAsync(ProcessSetRule rule, CancellationToken ct = default);

    /// <summary>Dry run of a Process Sets rule.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status with the preview.</returns>
    Task<ServiceStatus> PlanProcessSetAsync(ProcessSetRule rule, CancellationToken ct = default);

    /// <summary>Removes a Process Sets rule.</summary>
    /// <param name="app">The rule's app.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> RemoveProcessSetAsync(string app, CancellationToken ct = default);

    /// <summary>Turns a Process Sets rule on or off.</summary>
    /// <param name="app">The rule's app.</param>
    /// <param name="enabled">On or off.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> EnableProcessSetAsync(string app, bool enabled, CancellationToken ct = default);

    /// <summary>Saves a zSets power plan.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> SavePowerPlanAsync(PowerPlan plan, CancellationToken ct = default);

    /// <summary>Deletes a saved zSets power plan.</summary>
    /// <param name="name">Name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> DeletePowerPlanAsync(string name, CancellationToken ct = default);

    /// <summary>Installs a zSets power plan into Windows.</summary>
    /// <param name="name">Name.</param>
    /// <param name="force">Overwrite changes made outside zSets.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> InstallPowerPlanAsync(string name, bool force = false, CancellationToken ct = default);

    /// <summary>Removes an installed plan from Windows.</summary>
    /// <param name="name">Name.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status.</returns>
    Task<ServiceStatus> UninstallPowerPlanAsync(string name, CancellationToken ct = default);

    /// <summary>Reads a <c>.pow</c> file, or installs it whole.</summary>
    /// <param name="data">The file's bytes.</param>
    /// <param name="name">Name for the plan, or null.</param>
    /// <param name="installWhole">Install the whole file into Windows.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <returns>The status with the import report.</returns>
    Task<ServiceStatus> ImportPowerPlanAsync(byte[] data, string? name = null, bool installWhole = false, CancellationToken ct = default);
}
