using System.Globalization;
using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Win32;

namespace ZSets.Cli;

/// <summary>
/// <c>zsets power [profile]</c>: shows the active power plan and the processor settings zSets knows, and with a profile
/// what its session plan would change. Read only.
/// </summary>
internal static class PowerCommand
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Shipped plans and the ones saved through the service (read only here).</summary>
    public static PowerPlanCatalog Plans { get; } = new(ZSets.Service.ServicePaths.PowerPlans);

    public static int Run(string[] options)
    {
        if (options.Length > 1 || (options.Length == 1 && options[0].StartsWith("--", StringComparison.Ordinal)))
        {
            return Program.Fail($"Unknown option for power: {string.Join(' ', options)}");
        }

        var profile = options.Length == 1 ? Program.LoadProfile(options[0]) : null;
        var power = new Win32PowerControl();
        var active = power.GetActiveScheme();
        if (!active.IsOk)
        {
            Console.Error.WriteLine($"error: cannot read the active power plan ({active.Status}, error {active.ErrorCode}).");
            return 1;
        }

        Console.WriteLine($"Active plan {ActivePlanText(power)}");
        if (profile is not null)
        {
            Console.WriteLine($"Profile     {profile.Name}: {PlanReport.DescribePower(profile.Power)}");
        }

        Console.WriteLine();
        Console.WriteLine($"{"Setting",-18} {"AC",5} {"DC",5}  {(profile is null ? "Description" : "Profile")}");
        var wanted = new Dictionary<PowerSettingId, uint>();
        if (profile is { Power.Mode: PowerMode.Session })
        {
            foreach (var (id, value) in profile.Power.Resolve(Plans))
            {
                wanted[id] = value;
            }
        }

        var rows = PowerSettings.Known.Select(k => (k.Id, k.Description)).ToList();
        rows.AddRange(wanted.Keys.Where(id => rows.All(r => r.Id != id)).Select(id => (id, "(by GUID)")));
        foreach (var (id, description) in rows)
        {
            var ac = Value(power.ReadValue(active.Value, id, PowerSource.AC));
            var dc = Value(power.ReadValue(active.Value, id, PowerSource.DC));
            var last = profile is null
                ? description
                : wanted.TryGetValue(id, out var v) ? string.Create(Inv, $"→ {v}") : string.Empty;
            Console.WriteLine($"{PowerSettings.Name(id),-18} {ac,5} {dc,5}  {last}");
        }

        Console.WriteLine();
        Console.WriteLine("'missing' means this Windows does not have the setting. Class 1 (suffix 1) = P-cores on a hybrid CPU.");
        return 0;
    }

    /// <summary>The active plan as <c>name (guid)</c>, marked when it is a zSets session plan.</summary>
    /// <param name="power">Power calls.</param>
    /// <returns>Text.</returns>
    public static string ActivePlanText(IPowerControl power)
    {
        var active = power.GetActiveScheme();
        if (!active.IsOk)
        {
            return string.Create(Inv, $"unknown ({active.Status}, error {active.ErrorCode})");
        }

        var name = power.GetSchemeName(active.Value) is { IsOk: true } n ? n.Value! : "unnamed";
        var mark = name.StartsWith(PowerSession.SchemeNamePrefix, StringComparison.Ordinal) ? " · created by zSets" : string.Empty;
        return $"{name} ({active.Value}){mark}";
    }

    private static string Value(ControlResult<uint> result) => result.Status switch
    {
        ControlStatus.Ok => result.Value.ToString(Inv),
        ControlStatus.Gone => "missing",
        ControlStatus.AccessDenied => "denied",
        _ => "error",
    };
}
