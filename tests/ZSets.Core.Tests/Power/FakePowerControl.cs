using ZSets.Core.Applying;
using ZSets.Core.Power;

namespace ZSets.Core.Tests.Power;

/// <summary>An in-memory set of power plans that behaves like powrprof for the calls zSets makes.</summary>
internal sealed class FakePowerControl : IPowerControl
{
    public static readonly Guid UserPlan = new("11111111-2222-3333-4444-555555555555");

    public Dictionary<Guid, Plan> Plans { get; } = [];

    public Guid Active { get; set; }

    /// <summary>Plans that were written to (values or names), to check that user plans are never edited.</summary>
    public HashSet<Guid> Written { get; } = [];

    /// <summary>Settings that exist on this fake Windows.</summary>
    public HashSet<PowerSettingId> Existing { get; } = [.. PowerSettings.Known.Select(k => k.Id)];

    public ControlStatus FailDuplicate { get; set; } = ControlStatus.Ok;

    public ControlStatus FailActivate { get; set; } = ControlStatus.Ok;

    public ControlStatus FailDelete { get; set; } = ControlStatus.Ok;

    /// <summary>Files <see cref="ImportScheme"/> can read, by path.</summary>
    public Dictionary<string, Plan> Files { get; } = [];

    public FakePowerControl()
    {
        Plans[PowerSettings.BalancedScheme] = new Plan("Balanced");
        Plans[UserPlan] = new Plan("My plan");
        Active = UserPlan;
    }

    public sealed class Plan(string name)
    {
        public string Name { get; set; } = name;

        public Dictionary<(PowerSettingId, PowerSource), uint> Values { get; } = [];

        public Plan Copy()
        {
            var copy = new Plan(Name);
            foreach (var (k, v) in Values)
            {
                copy.Values[k] = v;
            }

            return copy;
        }
    }

    public ControlResult<Guid> GetActiveScheme() => new(ControlStatus.Ok, Active);

    public ControlResult SetActiveScheme(Guid scheme)
    {
        if (FailActivate != ControlStatus.Ok && scheme != UserPlan && scheme != PowerSettings.BalancedScheme)
        {
            return new(FailActivate, 5);
        }

        if (!Plans.ContainsKey(scheme))
        {
            return new(ControlStatus.Gone, 2);
        }

        Active = scheme;
        return ControlResult.Ok;
    }

    public ControlResult DuplicateScheme(Guid source, Guid destination)
    {
        if (FailDuplicate != ControlStatus.Ok)
        {
            return new(FailDuplicate, 5);
        }

        if (Plans.ContainsKey(destination))
        {
            return new(ControlStatus.Failed, 183);
        }

        Plans[destination] = Plans[source].Copy();
        return ControlResult.Ok;
    }

    public ControlResult DeleteScheme(Guid scheme)
    {
        if (FailDelete != ControlStatus.Ok)
        {
            return new(FailDelete, 5);
        }

        if (scheme == Active)
        {
            return new(ControlStatus.Failed, 87);
        }

        return Plans.Remove(scheme) ? ControlResult.Ok : new(ControlStatus.Gone, 2);
    }

    public ControlResult<string> GetSchemeName(Guid scheme) =>
        Plans.TryGetValue(scheme, out var p) ? new(ControlStatus.Ok, p.Name) : new(ControlStatus.Gone, null, 2);

    public ControlResult SetSchemeName(Guid scheme, string name)
    {
        Written.Add(scheme);
        Plans[scheme].Name = name;
        return ControlResult.Ok;
    }

    public ControlResult<uint> ReadValue(Guid scheme, PowerSettingId setting, PowerSource source)
    {
        if (!Plans.TryGetValue(scheme, out var p) || !Existing.Contains(setting))
        {
            return new(ControlStatus.Gone, 0, 2);
        }

        return new(ControlStatus.Ok, p.Values.GetValueOrDefault((setting, source)));
    }

    public ControlResult WriteValue(Guid scheme, PowerSettingId setting, PowerSource source, uint value)
    {
        Written.Add(scheme);
        Plans[scheme].Values[(setting, source)] = value;
        return ControlResult.Ok;
    }

    public ControlResult ImportScheme(string path, Guid destination)
    {
        if (!Files.TryGetValue(path, out var plan))
        {
            return new(ControlStatus.Failed, 1168);
        }

        Plans[destination] = plan.Copy();
        return ControlResult.Ok;
    }

    public ControlResult<IReadOnlyList<PowerSettingId>> ListSettings(Guid scheme) =>
        Plans.TryGetValue(scheme, out var p)
            ? new(ControlStatus.Ok, [.. Existing.Union(p.Values.Keys.Select(k => k.Item1))])
            : new(ControlStatus.Gone, null, 2);
}
