using ZSets.Core.Applying;

namespace ZSets.Core.Tests.Applying;

/// <summary>A process as the fake sees it: the state Windows would hold, plus switches to make calls fail.</summary>
internal sealed class FakeProcess(int id, long created)
{
    public int Id { get; } = id;

    public long Created { get; set; } = created;

    public bool Exited { get; set; }

    public List<uint> CpuSets { get; set; } = [];

    public PowerThrottlingState Throttling { get; set; }

    public PriorityClass Priority { get; set; } = PriorityClass.Normal;

    /// <summary>Every open fails with access denied (protected process).</summary>
    public bool DenyOpen { get; set; }

    /// <summary>Reads work but every change is denied (elevated process seen from a normal user).</summary>
    public bool DenyChanges { get; set; }

    /// <summary>Changes fail with this Win32 error.</summary>
    public int FailChangesWith { get; set; }

    public FakeProcess Snapshot() => new(Id, Created)
    {
        Exited = Exited,
        CpuSets = [.. CpuSets],
        Throttling = Throttling,
        Priority = Priority,
    };
}

/// <summary>In-memory <see cref="IProcessControl"/> that logs every call by process ID.</summary>
internal sealed class FakeProcessControl : IProcessControl
{
    private readonly Dictionary<int, FakeProcess> _processes = [];

    public List<(int Pid, string Call)> Calls { get; } = [];

    /// <summary>Runs before every change, to look at the journal at that moment.</summary>
    public Action<int, string>? BeforeChange { get; set; }

    public FakeProcess Add(int pid, long created = 1000)
    {
        var p = new FakeProcess(pid, created);
        _processes[pid] = p;
        return p;
    }

    public FakeProcess this[int pid] => _processes[pid];

    public IEnumerable<string> CallsOn(int pid) => Calls.Where(c => c.Pid == pid).Select(c => c.Call);

    public ControlResult<ProcessKey> Identify(int processId)
    {
        Calls.Add((processId, nameof(Identify)));
        if (!_processes.TryGetValue(processId, out var p) || p.Exited)
        {
            return new(ControlStatus.Gone, default);
        }

        return p.DenyOpen ? new(ControlStatus.AccessDenied, default, 5) : new(ControlStatus.Ok, new ProcessKey(processId, p.Created));
    }

    public ControlResult<IReadOnlyList<uint>> GetDefaultCpuSets(ProcessKey process) =>
        Read(process, nameof(GetDefaultCpuSets), p => (IReadOnlyList<uint>)[.. p.CpuSets]);

    public ControlResult SetDefaultCpuSets(ProcessKey process, IReadOnlyList<uint> cpuSetIds) =>
        Change(process, nameof(SetDefaultCpuSets), p => p.CpuSets = [.. cpuSetIds]);

    public ControlResult<PowerThrottlingState> GetPowerThrottling(ProcessKey process) =>
        Read(process, nameof(GetPowerThrottling), p => p.Throttling);

    public ControlResult SetPowerThrottling(ProcessKey process, PowerThrottlingState state) =>
        Change(process, nameof(SetPowerThrottling), p => p.Throttling = state);

    public ControlResult<PriorityClass> GetPriorityClass(ProcessKey process) =>
        Read(process, nameof(GetPriorityClass), p => p.Priority);

    public ControlResult SetPriorityClass(ProcessKey process, PriorityClass priority) =>
        Change(process, nameof(SetPriorityClass), p => p.Priority = priority);

    private ControlResult<T> Read<T>(ProcessKey key, string call, Func<FakeProcess, T> read)
    {
        Calls.Add((key.ProcessId, call));
        return Find(key, out var p) is { } failure ? new(failure.Status, default, failure.ErrorCode) : new(ControlStatus.Ok, read(p!));
    }

    private ControlResult Change(ProcessKey key, string call, Action<FakeProcess> change)
    {
        Calls.Add((key.ProcessId, call));
        if (Find(key, out var p) is { } failure)
        {
            return failure;
        }

        if (p!.DenyChanges)
        {
            return new(ControlStatus.AccessDenied, 5);
        }

        if (p.FailChangesWith != 0)
        {
            return new(ControlStatus.Failed, p.FailChangesWith);
        }

        BeforeChange?.Invoke(key.ProcessId, call);
        change(p);
        return ControlResult.Ok;
    }

    private ControlResult? Find(ProcessKey key, out FakeProcess? process)
    {
        if (!_processes.TryGetValue(key.ProcessId, out process) || process.Exited || process.Created != key.CreationTime)
        {
            return new ControlResult(ControlStatus.Gone);
        }

        return process.DenyOpen ? new ControlResult(ControlStatus.AccessDenied, 5) : null;
    }
}
