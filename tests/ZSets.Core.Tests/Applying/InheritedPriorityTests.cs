using ZSets.Core.Applying;
using ZSets.Core.Policies;

namespace ZSets.Core.Tests.Applying;

/// <summary>
/// A process started by a parent that zSets lowered to BelowNormal or Idle inherits that class from Windows. Its
/// priority is zSets's doing, so it must be journaled and undone with the rest (lab, 2026-12-15: children of a lowered
/// shell kept BelowNormal after the session ended).
/// </summary>
public sealed class InheritedPriorityTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 6, 10, 0, TimeSpan.Zero);

    private readonly FakeProcessControl _control = new();
    private readonly MemoryJournalStore _store = new();
    private readonly SteppedTime _time = new(T0);
    private readonly JournalSession _journal;
    private readonly Applier _applier;

    private static readonly ProcessInfo Parent = new(5000, "claude", 1);

    public InheritedPriorityTests()
    {
        _control.Add(Parent.Id, created: T0.AddHours(-1).ToFileTime()).Priority = PriorityClass.AboveNormal;
        _journal = JournalSession.Start(_store, "test", 42, _time);
        _applier = new Applier(_control, _journal, _time);
    }

    private static PolicyAction[] Lower(ProcessInfo p, BackgroundPriority priority = BackgroundPriority.BelowNormal) =>
        [new SetPriorityAction(p, priority)];

    private ProcessInfo StartChild(int pid, DateTimeOffset created, PriorityClass priority, int parent = 5000)
    {
        _control.Add(pid, created: created.ToFileTime()).Priority = priority;
        return new ProcessInfo(pid, "cmd", 1, ParentId: parent, CreationTime: created.ToFileTime());
    }

    private IReadOnlyList<ActionOutcome> Apply(IReadOnlyList<PolicyAction> actions, params int[] running) =>
        _applier.Apply(actions, running);

    [Fact]
    public void A_child_that_inherited_the_lowered_class_is_journaled_and_restored_to_normal()
    {
        Apply(Lower(Parent), Parent.Id);
        _time.Now = T0.AddSeconds(30);
        var child = StartChild(5001, T0.AddSeconds(20), PriorityClass.BelowNormal);

        var outcome = Assert.Single(Apply(Lower(child), Parent.Id, child.Id));

        Assert.Equal(ActionStatus.Applied, outcome.Status);
        Assert.DoesNotContain(_control.CallsOn(child.Id), c => c == "SetPriorityClass");
        var entry = Assert.Single(_store.Current!.Entries.OfType<PriorityEntry>(), e => e.ProcessId == child.Id);
        Assert.Equal(PriorityClass.Normal, entry.Previous);
        Assert.Equal(PriorityClass.BelowNormal, entry.Applied);
        Assert.True(entry.Inherited);

        Restorer.Restore(_control, _journal);

        Assert.Equal(PriorityClass.Normal, _control[child.Id].Priority);
        Assert.Equal(PriorityClass.AboveNormal, _control[Parent.Id].Priority);
    }

    [Fact]
    public void A_grandchild_inherits_through_a_child_that_inherited()
    {
        Apply(Lower(Parent), Parent.Id);
        var child = StartChild(5001, T0.AddSeconds(20), PriorityClass.BelowNormal);
        _time.Now = T0.AddSeconds(30);
        Apply(Lower(child), Parent.Id, child.Id);
        var grandchild = StartChild(5002, T0.AddSeconds(40), PriorityClass.BelowNormal, parent: child.Id);
        _time.Now = T0.AddSeconds(50);

        Apply(Lower(grandchild), Parent.Id, child.Id, grandchild.Id);
        Restorer.Restore(_control, _journal);

        Assert.Equal(PriorityClass.Normal, _control[grandchild.Id].Priority);
    }

    [Fact]
    public void A_parent_that_was_below_normal_before_passes_below_normal_on_when_lowered_to_idle()
    {
        _control[Parent.Id].Priority = PriorityClass.BelowNormal;
        Apply(Lower(Parent, BackgroundPriority.Idle), Parent.Id);
        var child = StartChild(5001, T0.AddSeconds(20), PriorityClass.Idle);
        _time.Now = T0.AddSeconds(30);

        Apply(Lower(child, BackgroundPriority.Idle), Parent.Id, child.Id);
        Restorer.Restore(_control, _journal);

        Assert.Equal(PriorityClass.BelowNormal, _control[child.Id].Priority);
        Assert.Equal(PriorityClass.BelowNormal, _control[Parent.Id].Priority);
    }

    [Fact]
    public void A_child_started_before_the_parent_was_lowered_is_left_alone()
    {
        var child = StartChild(5001, T0.AddSeconds(-20), PriorityClass.BelowNormal);
        Apply(Lower(Parent), Parent.Id);

        var outcome = Assert.Single(Apply(Lower(child), Parent.Id, child.Id));

        Assert.Equal(ActionStatus.AlreadySet, outcome.Status);
        Assert.DoesNotContain(_store.Current!.Entries.OfType<PriorityEntry>(), e => e.ProcessId == child.Id);
    }

    [Fact]
    public void A_child_of_a_running_parent_zsets_did_not_lower_is_left_alone()
    {
        _control.Add(7000, created: T0.AddHours(-2).ToFileTime()).Priority = PriorityClass.BelowNormal;
        var child = StartChild(5001, T0.AddSeconds(20), PriorityClass.BelowNormal, parent: 7000);
        Apply(Lower(Parent), Parent.Id);

        var outcome = Assert.Single(Apply(Lower(child), Parent.Id, child.Id, 7000));

        Assert.Equal(ActionStatus.AlreadySet, outcome.Status);
        Assert.DoesNotContain(_store.Current!.Entries.OfType<PriorityEntry>(), e => e.ProcessId == child.Id);
    }

    [Fact]
    public void A_child_that_changed_its_own_class_is_left_alone()
    {
        Apply(Lower(Parent), Parent.Id);
        var child = StartChild(5001, T0.AddSeconds(20), PriorityClass.Idle);

        var outcome = Assert.Single(Apply(Lower(child), Parent.Id, child.Id));

        Assert.Equal(ActionStatus.AlreadySet, outcome.Status);
        Assert.DoesNotContain(_store.Current!.Entries.OfType<PriorityEntry>(), e => e.ProcessId == child.Id);
    }

    [Fact]
    public void A_child_whose_short_lived_parent_already_exited_is_journaled_and_restored()
    {
        // Lab 2026-12-16: WindowsTerminal was started through a launcher process that inherited BelowNormal from the
        // lowered explorer and exited before zSets saw it.
        Apply(Lower(Parent), Parent.Id);
        var child = StartChild(5001, T0.AddSeconds(20), PriorityClass.BelowNormal, parent: 7000);
        _time.Now = T0.AddSeconds(30);

        var outcome = Assert.Single(Apply(Lower(child), Parent.Id, child.Id));

        Assert.Equal(ActionStatus.Applied, outcome.Status);
        Restorer.Restore(_control, _journal);
        Assert.Equal(PriorityClass.Normal, _control[child.Id].Priority);
    }

    [Fact]
    public void A_child_whose_parent_id_was_reused_counts_as_having_an_exited_parent()
    {
        Apply(Lower(Parent), Parent.Id);
        _control.Add(7000, created: T0.AddSeconds(25).ToFileTime());
        var child = StartChild(5001, T0.AddSeconds(20), PriorityClass.BelowNormal, parent: 7000);

        Apply(Lower(child), Parent.Id, child.Id, 7000);
        Restorer.Restore(_control, _journal);

        Assert.Equal(PriorityClass.Normal, _control[child.Id].Priority);
    }

    [Fact]
    public void A_child_with_an_exited_parent_started_before_the_session_is_left_alone()
    {
        var child = StartChild(5001, T0.AddSeconds(-20), PriorityClass.BelowNormal, parent: 7000);
        Apply(Lower(Parent), Parent.Id);

        var outcome = Assert.Single(Apply(Lower(child), Parent.Id, child.Id));

        Assert.Equal(ActionStatus.AlreadySet, outcome.Status);
    }

    [Fact]
    public void A_parent_and_its_child_in_the_same_pass_are_handled_parent_first()
    {
        Apply(Lower(Parent), Parent.Id);
        var middle = StartChild(5002, T0.AddSeconds(20), PriorityClass.BelowNormal);
        var child = StartChild(5001, T0.AddSeconds(25), PriorityClass.BelowNormal, parent: middle.Id);
        _time.Now = T0.AddSeconds(30);

        Apply([.. Lower(child), .. Lower(middle)], Parent.Id, child.Id, middle.Id);
        Restorer.Restore(_control, _journal);

        Assert.Equal(PriorityClass.Normal, _control[middle.Id].Priority);
        Assert.Equal(PriorityClass.Normal, _control[child.Id].Priority);
    }

    private sealed class SteppedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
