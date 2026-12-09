using ZSets.Core.Applying;
using ZSets.Core.Policies;

namespace ZSets.Core.Tests.Applying;

public sealed class RestorerTests
{
    private readonly FakeProcessControl _control = new();
    private readonly MemoryJournalStore _store = new();
    private readonly TimeProvider _time = TimeProvider.System;

    private JournalSession JournalWith(params JournalEntry[] entries)
    {
        var journal = JournalSession.Start(_store, "test", 42, _time);
        foreach (var e in entries)
        {
            journal.Add(e);
        }

        return JournalSession.Open(_store)!;
    }

    private static CpuSetsEntry CpuSets(int pid, long created, uint[] previous, uint[] applied) => new()
    {
        ProcessId = pid,
        CreationTime = created,
        ProcessName = $"p{pid}.exe",
        Side = PlanSide.Background,
        Previous = previous,
        Applied = applied,
    };

    [Fact]
    public void Restores_previous_values_newest_first()
    {
        var p = _control.Add(10, created: 5);
        p.CpuSets = [0x110, 0x111];
        p.Priority = PriorityClass.BelowNormal;
        p.Throttling = new PowerThrottlingState(1, 1);
        var journal = JournalWith(
            CpuSets(10, 5, [0x100], [0x110, 0x111]),
            new EcoQoSEntry { ProcessId = 10, CreationTime = 5, ProcessName = "p10.exe", Previous = default, Applied = new(1, 1) },
            new PriorityEntry { ProcessId = 10, CreationTime = 5, ProcessName = "p10.exe", Previous = PriorityClass.High, Applied = PriorityClass.BelowNormal });

        var outcomes = Restorer.Restore(_control, journal);

        Assert.Equal([typeof(PriorityEntry), typeof(EcoQoSEntry), typeof(CpuSetsEntry)], outcomes.Select(o => o.Entry.GetType()));
        Assert.All(outcomes, o => Assert.Equal(RestoreStatus.Restored, o.Status));
        Assert.Equal([0x100u], p.CpuSets);
        Assert.Equal(default, p.Throttling);
        Assert.Equal(PriorityClass.High, p.Priority);
        Assert.Null(_store.Current);
    }

    [Fact]
    public void An_exited_process_is_settled()
    {
        var journal = JournalWith(CpuSets(10, 5, [], [0x100]));

        var outcome = Assert.Single(Restorer.Restore(_control, journal));

        Assert.Equal(RestoreStatus.ProcessExited, outcome.Status);
        Assert.Null(_store.Current);
    }

    [Fact]
    public void A_reused_process_ID_is_never_touched()
    {
        var stranger = _control.Add(10, created: 777);
        stranger.CpuSets = [0x100];
        var journal = JournalWith(CpuSets(10, 5, [], [0x100]));

        var outcome = Assert.Single(Restorer.Restore(_control, journal));

        Assert.Equal(RestoreStatus.ProcessExited, outcome.Status);
        Assert.Equal([0x100u], stranger.CpuSets);
        Assert.DoesNotContain(_control.Calls, c => c.Call == "SetDefaultCpuSets");
    }

    [Fact]
    public void A_value_changed_by_someone_else_is_left_alone()
    {
        var p = _control.Add(10, created: 5);
        p.CpuSets = [0x105];
        var journal = JournalWith(CpuSets(10, 5, [], [0x100]));

        var outcome = Assert.Single(Restorer.Restore(_control, journal));

        Assert.Equal(RestoreStatus.ChangedByOthers, outcome.Status);
        Assert.Equal([0x105u], p.CpuSets);
        Assert.Null(_store.Current);
    }

    [Fact]
    public void CPU_Set_order_does_not_matter()
    {
        var p = _control.Add(10, created: 5);
        p.CpuSets = [0x101, 0x100];
        var journal = JournalWith(CpuSets(10, 5, [], [0x100, 0x101]));

        Assert.Equal(RestoreStatus.Restored, Assert.Single(Restorer.Restore(_control, journal)).Status);
        Assert.Empty(p.CpuSets);
    }

    [Fact]
    public void Entries_that_cannot_be_undone_stay_in_the_journal()
    {
        var denied = _control.Add(10, created: 5);
        denied.CpuSets = [0x100];
        denied.DenyChanges = true;
        var fine = _control.Add(11, created: 6);
        fine.CpuSets = [0x100];
        var journal = JournalWith(CpuSets(10, 5, [], [0x100]), CpuSets(11, 6, [], [0x100]));

        var outcomes = Restorer.Restore(_control, journal);

        Assert.Equal([RestoreStatus.Restored, RestoreStatus.AccessDenied], outcomes.Select(o => o.Status));
        var left = Assert.IsType<CpuSetsEntry>(Assert.Single(_store.Current!.Entries));
        Assert.Equal(10, left.ProcessId);

        denied.DenyChanges = false;
        var retry = Restorer.Restore(_control, JournalSession.Open(_store)!);
        Assert.Equal(RestoreStatus.Restored, Assert.Single(retry).Status);
        Assert.Null(_store.Current);
    }

    [Fact]
    public void An_empty_journal_is_deleted()
    {
        var journal = JournalSession.Start(_store, "test", 42, _time);
        journal.Add(CpuSets(1, 1, [], [1]));
        journal.Remove(journal.Entries[0]);

        Assert.Empty(Restorer.Restore(_control, JournalSession.Open(_store)!));
        Assert.Null(_store.Current);
    }
}
