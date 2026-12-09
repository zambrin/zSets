using ZSets.Core.Topology;

namespace ZSets.Core.Policies;

/// <summary>
/// A group of cores reserved for one side of a policy (the game or the background).
/// </summary>
/// <param name="Cores">Physical cores reserved for this side, including cores where only one SMT thread is used.</param>
/// <param name="LogicalProcessors">Logical processors handed out, in order. Their CPU Set IDs form the default CPU Set.</param>
public sealed record CoreAssignment(IReadOnlyList<PhysicalCore> Cores, IReadOnlyList<LogicalProcessor> LogicalProcessors)
{
    /// <summary>Number of logical processors (hardware threads) handed out. Every Game profile reports it (ADR-0004).</summary>
    public int LogicalProcessorCount => LogicalProcessors.Count;

    /// <summary>Number of physical cores reserved.</summary>
    public int PhysicalCoreCount => Cores.Count;

    /// <summary>CPU Set IDs to pass to <c>SetProcessDefaultCpuSets</c>.</summary>
    public IReadOnlyList<uint> CpuSetIds { get; } = [.. LogicalProcessors.Select(lp => lp.CpuSetId)];

    /// <summary>Tells whether a logical processor is part of the assignment.</summary>
    /// <param name="processor">The logical processor.</param>
    /// <returns>True when included.</returns>
    public bool Contains(LogicalProcessorRef processor) => LogicalProcessors.Any(lp => lp.Ref == processor);
}
