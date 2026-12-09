namespace ZSets.Core.Applying;

/// <summary>
/// Identifies one process instance: its ID plus its creation time, so a reused process ID is never mistaken for the
/// process zSets changed (process IDs are recycled by Windows).
/// </summary>
/// <param name="ProcessId">Process ID.</param>
/// <param name="CreationTime">Creation time as a Windows FILETIME (100 ns ticks since 1601, UTC).</param>
public readonly record struct ProcessKey(int ProcessId, long CreationTime);

/// <summary>Outcome of one call to <see cref="IProcessControl"/>.</summary>
public enum ControlStatus
{
    /// <summary>The call succeeded.</summary>
    Ok,
    /// <summary>Windows denied the handle or the change (protected process, elevated process, anti-cheat).</summary>
    AccessDenied,
    /// <summary>The process exited, or its ID now belongs to another process.</summary>
    Gone,
    /// <summary>Any other Windows error.</summary>
    Failed,
}

/// <summary>Result of a call that returns nothing.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="ErrorCode">Win32 error code when the call did not succeed, otherwise 0.</param>
public readonly record struct ControlResult(ControlStatus Status, int ErrorCode = 0)
{
    /// <summary>A successful result.</summary>
    public static ControlResult Ok { get; } = new(ControlStatus.Ok);

    /// <summary>True when <see cref="Status"/> is <see cref="ControlStatus.Ok"/>.</summary>
    public bool IsOk => Status == ControlStatus.Ok;
}

/// <summary>Result of a call that returns a value.</summary>
/// <typeparam name="T">Value type.</typeparam>
/// <param name="Status">Outcome.</param>
/// <param name="Value">The value when <paramref name="Status"/> is <see cref="ControlStatus.Ok"/>.</param>
/// <param name="ErrorCode">Win32 error code when the call did not succeed, otherwise 0.</param>
public readonly record struct ControlResult<T>(ControlStatus Status, T? Value, int ErrorCode = 0)
{
    /// <summary>True when <see cref="Status"/> is <see cref="ControlStatus.Ok"/>.</summary>
    public bool IsOk => Status == ControlStatus.Ok;

    /// <summary>The same failure without a value.</summary>
    public ControlResult WithoutValue => new(Status, ErrorCode);
}

/// <summary>Process priority classes, with their Win32 values.</summary>
public enum PriorityClass
{
    /// <summary><c>IDLE_PRIORITY_CLASS</c>.</summary>
    Idle = 0x40,
    /// <summary><c>BELOW_NORMAL_PRIORITY_CLASS</c>.</summary>
    BelowNormal = 0x4000,
    /// <summary><c>NORMAL_PRIORITY_CLASS</c>.</summary>
    Normal = 0x20,
    /// <summary><c>ABOVE_NORMAL_PRIORITY_CLASS</c>.</summary>
    AboveNormal = 0x8000,
    /// <summary><c>HIGH_PRIORITY_CLASS</c>.</summary>
    High = 0x80,
    /// <summary><c>REALTIME_PRIORITY_CLASS</c>.</summary>
    Realtime = 0x100,
}

/// <summary>Helpers for <see cref="PriorityClass"/>.</summary>
public static class PriorityClasses
{
    /// <summary>Orders priority classes from lowest (Idle = 0) to highest (Realtime = 5).</summary>
    /// <param name="priority">The class.</param>
    /// <returns>Its rank.</returns>
    public static int Rank(this PriorityClass priority) => priority switch
    {
        PriorityClass.Idle => 0,
        PriorityClass.BelowNormal => 1,
        PriorityClass.Normal => 2,
        PriorityClass.AboveNormal => 3,
        PriorityClass.High => 4,
        PriorityClass.Realtime => 5,
        _ => throw new ArgumentOutOfRangeException(nameof(priority), priority, "Unknown priority class."),
    };
}

/// <summary>
/// A process's power throttling (EcoQoS) state as <c>PROCESS_POWER_THROTTLING_STATE</c> holds it. A bit set in
/// <see cref="ControlMask"/> means the process manages that policy itself; the same bit in <see cref="StateMask"/>
/// turns it on. Both zero means Windows decides.
/// </summary>
/// <param name="ControlMask">Policies the process controls.</param>
/// <param name="StateMask">Policies turned on.</param>
public readonly record struct PowerThrottlingState(uint ControlMask, uint StateMask)
{
    /// <summary><c>PROCESS_POWER_THROTTLING_EXECUTION_SPEED</c>: EcoQoS.</summary>
    public const uint ExecutionSpeed = 0x1;

    /// <summary>True when EcoQoS is explicitly on.</summary>
    public bool EcoQoS => (ControlMask & ExecutionSpeed) != 0 && (StateMask & ExecutionSpeed) != 0;

    /// <summary>The same state with EcoQoS explicitly on; other policy bits are kept.</summary>
    /// <returns>The new state.</returns>
    public PowerThrottlingState WithEcoQoS() => new(ControlMask | ExecutionSpeed, StateMask | ExecutionSpeed);
}

/// <summary>
/// The handful of Windows calls the applier needs, one process at a time. Every call opens a handle with the smallest
/// right it needs, checks that <see cref="ProcessKey"/> still names the same process, and closes the handle before it
/// returns (ADR-0005). <c>ZSets.Win32.Win32ProcessControl</c> implements it; tests use a fake.
/// </summary>
public interface IProcessControl
{
    /// <summary>Reads a process's creation time to build its <see cref="ProcessKey"/>.</summary>
    /// <param name="processId">Process ID.</param>
    /// <returns>The key.</returns>
    ControlResult<ProcessKey> Identify(int processId);

    /// <summary>Reads the default CPU Set (<c>GetProcessDefaultCpuSets</c>). Empty means none.</summary>
    /// <param name="process">The process.</param>
    /// <returns>CPU Set IDs.</returns>
    ControlResult<IReadOnlyList<uint>> GetDefaultCpuSets(ProcessKey process);

    /// <summary>Sets the default CPU Set (<c>SetProcessDefaultCpuSets</c>). Empty clears it.</summary>
    /// <param name="process">The process.</param>
    /// <param name="cpuSetIds">CPU Set IDs.</param>
    /// <returns>The result.</returns>
    ControlResult SetDefaultCpuSets(ProcessKey process, IReadOnlyList<uint> cpuSetIds);

    /// <summary>Reads the power throttling state (<c>GetProcessInformation(ProcessPowerThrottling)</c>).</summary>
    /// <param name="process">The process.</param>
    /// <returns>The state.</returns>
    ControlResult<PowerThrottlingState> GetPowerThrottling(ProcessKey process);

    /// <summary>Sets the power throttling state (<c>SetProcessInformation(ProcessPowerThrottling)</c>).</summary>
    /// <param name="process">The process.</param>
    /// <param name="state">The state.</param>
    /// <returns>The result.</returns>
    ControlResult SetPowerThrottling(ProcessKey process, PowerThrottlingState state);

    /// <summary>Reads the priority class (<c>GetPriorityClass</c>).</summary>
    /// <param name="process">The process.</param>
    /// <returns>The class.</returns>
    ControlResult<PriorityClass> GetPriorityClass(ProcessKey process);

    /// <summary>Sets the priority class (<c>SetPriorityClass</c>). Never called on the game.</summary>
    /// <param name="process">The process.</param>
    /// <param name="priority">The class.</param>
    /// <returns>The result.</returns>
    ControlResult SetPriorityClass(ProcessKey process, PriorityClass priority);
}
