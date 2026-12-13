using ZSets.Core.Power;
namespace ZSets.Core.Policies;

/// <summary>Which processes a profile steers (ADR-0004).</summary>
public enum PolicyKind
{
    /// <summary>Default CPU Set on the game only. Background processes are left alone.</summary>
    Game,
    /// <summary>Background processes are moved off the game's cores, with EcoQoS and lower priority. The game is never opened.</summary>
    Inverse,
    /// <summary>Both: the game on its cores and the background on the rest, with no core shared.</summary>
    InverseAndGame,
}

/// <summary>How many hardware threads of each SMT core the game gets.</summary>
public enum SmtUse
{
    /// <summary>Both threads of each P-core (16 logical processors on an i7-14700K).</summary>
    AllThreads,
    /// <summary>Only the first thread of each P-core ("no-SMT" profile). The sibling is left idle, not given to the background.</summary>
    OneThreadPerCore,
}

/// <summary>Priority class given to background processes by the Inverse policy. The game's priority is never changed.</summary>
public enum BackgroundPriority
{
    /// <summary>Leave the priority class as it is.</summary>
    Unchanged,
    /// <summary><c>BELOW_NORMAL_PRIORITY_CLASS</c>.</summary>
    BelowNormal,
    /// <summary><c>IDLE_PRIORITY_CLASS</c>.</summary>
    Idle,
}

/// <summary>Which background processes the Inverse policy steers.</summary>
public enum BackgroundScope
{
    /// <summary>Every process that is not the game and not on the never-touch list.</summary>
    AllOther,
    /// <summary>Only the processes named in <see cref="BackgroundRules.Processes"/>.</summary>
    Listed,
}

/// <summary>
/// A per-game profile: which executables are the game, which policy to use and on which cores. Read from JSON with
/// <see cref="ProfileJson"/>; see <c>docs/policies.md</c> for the format.
/// </summary>
/// <remarks>
/// Properties have setters, not <c>init</c>: the System.Text.Json source generator sets every <c>init</c> property in
/// one object initializer and would replace the defaults below with <c>default(T)</c> for missing JSON members.
/// </remarks>
public sealed record Profile
{
    /// <summary>The schema version this build writes and understands.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Format version of the document.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Short unique name, for example <c>cs2-inverse</c>.</summary>
    public required string Name { get; set; }

    /// <summary>Free text shown to the user.</summary>
    public string? Description { get; set; }

    /// <summary>Executable names of the game, for example <c>cs2.exe</c>. Case is ignored; <c>.exe</c> is optional.</summary>
    public required IReadOnlyList<string> Executables { get; set; }

    /// <summary>Which policy to apply.</summary>
    public PolicyKind Policy { get; set; } = PolicyKind.Inverse;

    /// <summary>
    /// The game's cores. With the Inverse policy the game is not steered, but these cores (and their SMT siblings) are
    /// still the ones kept free of background work.
    /// </summary>
    public GameCores GameCores { get; set; } = new();

    /// <summary>What the Inverse policy does to background processes.</summary>
    public BackgroundRules Background { get; set; } = new();

    /// <summary>How the game chain (launcher ancestry, launcher helpers, children) is built (ADR-0014).</summary>
    public ChainRules Chain { get; set; } = new();

    /// <summary>The power plan during the game session (ADR-0015). Default: coexist, the plan is not touched.</summary>
    public PowerRules Power { get; set; } = new();

    /// <summary>
    /// Extra process names this profile must never steer, on top of the built-in <see cref="NeverTouchList"/>.
    /// Supports <c>*</c> wildcards.
    /// </summary>
    public IReadOnlyList<string> NeverTouch { get; set; } = [];
}

/// <summary>Selects the game's cores from the topology.</summary>
public sealed record GameCores
{
    /// <summary>Include every P-core. Requires a hybrid CPU.</summary>
    public bool PerformanceCores { get; set; } = true;

    /// <summary>Threads per P-core.</summary>
    public SmtUse Smt { get; set; } = SmtUse.AllThreads;

    /// <summary>
    /// Also give the game the first <c>N</c> E-core clusters (cores that share one L2). On an i7-14700K, 2 adds
    /// 8 E-cores for 24 logical processors in total ("P + 2 E clusters").
    /// </summary>
    public int EfficiencyClusters { get; set; }

    /// <summary>
    /// Leave the core of logical processor 0 (with its SMT sibling) out of the game's set. Windows services most
    /// interrupts and DPCs on CPU 0, and the game's main thread spends much of its time there (2026-12-12 traces).
    /// </summary>
    public bool SkipFirstCore { get; set; }
}

/// <summary>What the Inverse policy does to background processes.</summary>
public sealed record BackgroundRules
{
    /// <summary>
    /// Restrict background processes to the last <c>N</c> E-core clusters that the game does not use. <c>null</c> means
    /// every core the game does not use, except the preferred (favored) cores.
    /// </summary>
    public int? EfficiencyClusters { get; set; }

    /// <summary>Turn on EcoQoS (power throttling) for background processes.</summary>
    public bool EcoQoS { get; set; } = true;

    /// <summary>Priority class for background processes.</summary>
    public BackgroundPriority Priority { get; set; } = BackgroundPriority.BelowNormal;

    /// <summary>Which processes count as background.</summary>
    public BackgroundScope Scope { get; set; } = BackgroundScope.AllOther;

    /// <summary>Process names steered when <see cref="Scope"/> is <see cref="BackgroundScope.Listed"/>. Supports <c>*</c>.</summary>
    public IReadOnlyList<string> Processes { get; set; } = [];

    /// <summary>
    /// Also steer processes outside the game's Windows session (services in session 0). Off by default: services host
    /// audio, input and drivers.
    /// </summary>
    public bool IncludeServices { get; set; }
}

/// <summary>How the game chain is built (ADR-0014). The chain gets the game's side of every policy.</summary>
public sealed record ChainRules
{
    /// <summary>
    /// Build the chain. Off means only the processes named in <see cref="Profile.Executables"/> are the game, as
    /// before ADR-0014.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Extra launcher names where the walk up from the game stops, on top of <see cref="GameChain.KnownLaunchers"/>.
    /// Supports <c>*</c>.
    /// </summary>
    public IReadOnlyList<string> Launchers { get; set; } = [];

    /// <summary>
    /// Also put the launcher's other descendants in the chain, such as <c>steamwebhelper.exe</c>, which draws the Steam
    /// overlay.
    /// </summary>
    public bool IncludeLauncherTree { get; set; } = true;
}

/// <summary>How a profile treats the Windows power plan (ADR-0006, ADR-0015).</summary>
public enum PowerMode
{
    /// <summary>Leave the power plan to Windows and the user (the default). Vendor drivers that rely on Balanced keep working.</summary>
    Coexist,
    /// <summary>zSets in control while the game runs: a copy of the active plan with <see cref="PowerRules.Settings"/>.</summary>
    Session,
}

/// <summary>The power plan section of a profile.</summary>
public sealed record PowerRules
{
    /// <summary>Coexist (default) or Session.</summary>
    public PowerMode Mode { get; set; } = PowerMode.Coexist;

    /// <summary>
    /// Settings of the session plan: <c>powercfg</c> alias (see <c>docs/power.md</c>) or <c>subgroup-guid/setting-guid</c>
    /// to value. Each value is written for both AC and DC. Only with <see cref="PowerMode.Session"/>.
    /// </summary>
    public IReadOnlyDictionary<string, uint> Settings { get; set; } = new Dictionary<string, uint>();

    /// <summary>
    /// Name of a zSets power plan (ADR-0020), for example <c>boost</c>, used instead of <see cref="Settings"/>. Only with
    /// <see cref="PowerMode.Session"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Plan { get; set; }

    /// <summary>The settings of the session plan: the named plan's (looked up in <paramref name="plans"/>) or the inline ones.</summary>
    /// <param name="plans">Where to find a named plan; shipped plans only when null.</param>
    /// <returns>Setting IDs and values; empty with <see cref="PowerMode.Coexist"/>.</returns>
    /// <exception cref="PolicyException">The named plan does not exist.</exception>
    public IReadOnlyList<(PowerSettingId Id, uint Value)> Resolve(PowerPlanCatalog? plans = null)
    {
        if (Mode == PowerMode.Coexist)
        {
            return [];
        }

        if (Plan is { } name)
        {
            return (plans ?? new PowerPlanCatalog()).Get(name).Resolve();
        }

        return [.. Settings.Select(kv =>
        {
            PowerSettings.TryResolve(kv.Key, out var id, out _);
            return (id, kv.Value);
        })];
    }
}
