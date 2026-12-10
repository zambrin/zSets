using System.Diagnostics;
using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Win32;

namespace ZSets.Hardware.Tests;

/// <summary>
/// Applies and restores real changes on a throwaway child process (ping.exe) through <see cref="Win32ProcessControl"/>.
/// Any Windows machine works, so these run in CI; they never touch another process.
/// </summary>
public sealed class ProcessControlTests : IDisposable
{
    private readonly Process _child;
    private readonly Win32ProcessControl _control = new();

    public ProcessControlTests()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        _child = Process.Start(new ProcessStartInfo("ping.exe", "-n 120 127.0.0.1")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        })!;
    }

    public void Dispose()
    {
        if (_child is not null)
        {
            _child.Kill();
            _child.WaitForExit();
            _child.Dispose();
        }
    }

    private ProcessKey Key()
    {
        var id = _control.Identify(_child.Id);
        Assert.True(id.IsOk, $"Identify: {id.Status} {id.ErrorCode}");
        return id.Value;
    }

    [Fact]
    public void Identify_gives_a_stable_key_and_rejects_unknown_IDs()
    {
        Assert.Equal(Key(), Key());
        Assert.Equal(ControlStatus.Gone, _control.GetDefaultCpuSets(Key() with { CreationTime = 1 }).Status);
    }

    [Fact]
    public void Process_list_gives_parent_and_creation_time_without_a_handle()
    {
        var snapshot = ProcessLister.Snapshot();

        var child = Assert.Single(snapshot, p => p.Id == _child.Id);
        Assert.Equal("PING", child.Name.ToUpperInvariant());
        Assert.Equal(Environment.ProcessId, child.ParentId);
        Assert.Equal(Key().CreationTime, child.CreationTime);
        Assert.Contains(snapshot, p => p.Id == 4 && p.Name == "System");
        Assert.Contains(snapshot, p => p.Id == 0);

        // The test host and its child form a chain when the child is the "game".
        var chain = GameChain.Build(snapshot, [child], new ChainRules());
        Assert.Equal(ChainRole.Game, chain.Find(child.Id)!.Role);
    }

    [Fact]
    public void CPU_Sets_round_trip()
    {
        var key = Key();
        var first = TopologyReader.ReadCpuSets()[0].Id;

        Assert.Empty(_control.GetDefaultCpuSets(key).Value!);
        Assert.True(_control.SetDefaultCpuSets(key, [first]).IsOk);
        Assert.Equal([first], _control.GetDefaultCpuSets(key).Value!);
        Assert.True(_control.SetDefaultCpuSets(key, []).IsOk);
        Assert.Empty(_control.GetDefaultCpuSets(key).Value!);
    }

    [Fact]
    public void EcoQoS_and_priority_round_trip()
    {
        var key = Key();
        var throttling = _control.GetPowerThrottling(key);
        Assert.True(throttling.IsOk, $"GetPowerThrottling: {throttling.Status} {throttling.ErrorCode}");

        Assert.True(_control.SetPowerThrottling(key, throttling.Value.WithEcoQoS()).IsOk);
        Assert.True(_control.GetPowerThrottling(key).Value.EcoQoS);
        Assert.True(_control.SetPowerThrottling(key, throttling.Value).IsOk);
        Assert.Equal(throttling.Value, _control.GetPowerThrottling(key).Value);

        // The child inherits the test host's class (BelowNormal on GitHub runners), so start from whatever it is.
        var priority = _control.GetPriorityClass(key);
        Assert.True(priority.IsOk, $"GetPriorityClass: {priority.Status} {priority.ErrorCode}");
        Assert.True(_control.SetPriorityClass(key, PriorityClass.Idle).IsOk);
        Assert.Equal(PriorityClass.Idle, _control.GetPriorityClass(key).Value);
        Assert.True(_control.SetPriorityClass(key, priority.Value).IsOk);
        Assert.Equal(priority.Value, _control.GetPriorityClass(key).Value);
    }

    [Fact]
    public void Applier_and_restorer_leave_no_residue()
    {
        var key = Key();
        var before = (_control.GetDefaultCpuSets(key).Value!, _control.GetPowerThrottling(key).Value, _control.GetPriorityClass(key).Value);
        var store = new MemoryJournalStore();
        var journal = JournalSession.Start(store, "ci", Environment.ProcessId, TimeProvider.System);
        var process = new ProcessInfo(_child.Id, "PING.EXE", 0);
        var ids = new[] { TopologyReader.ReadCpuSets()[^1].Id };
        var profile = new Profile { Name = "ci", Executables = ["none.exe"] };
        var plan = new PolicyPlan(
            profile,
            new CoreAssignment([], []),
            null,
            [],
            GameChain.Empty,
            0,
            [new SetDefaultCpuSetsAction(process, PlanSide.Background, ids), new SetEcoQoSAction(process), new SetPriorityAction(process, BackgroundPriority.Idle)],
            [],
            []);

        var outcomes = new Applier(_control, journal, TimeProvider.System).Apply(plan, [_child.Id]);

        Assert.All(outcomes, o => Assert.Equal(ActionStatus.Applied, o.Status));
        Assert.Equal(3, store.Current!.Entries.Count);
        Assert.Equal(PriorityClass.Idle, _control.GetPriorityClass(key).Value);

        var restored = Restorer.Restore(_control, JournalSession.Open(store)!);

        Assert.All(restored, r => Assert.Equal(RestoreStatus.Restored, r.Status));
        Assert.Null(store.Current);
        Assert.Equal(before, (_control.GetDefaultCpuSets(key).Value!, _control.GetPowerThrottling(key).Value, _control.GetPriorityClass(key).Value));
    }
}
