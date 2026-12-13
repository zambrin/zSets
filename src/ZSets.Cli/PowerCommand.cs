using System.Globalization;
using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.Watching;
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
    public static PowerPlanCatalog Catalog { get; } = new(ZSets.Service.ServicePaths.PowerPlans);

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
            foreach (var (id, value) in profile.Power.Resolve(Catalog))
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

    /// <summary><c>zsets power plans</c>: every zSets power plan, from the service when it runs, else shipped and saved files.</summary>
    /// <returns>Exit code.</returns>
    public static int Plans()
    {
        var status = TryStatus();
        var plans = status?.PowerPlans
            ?? [.. Catalog.All().Select(p => new PowerPlanStatus(p, PowerPlanCatalog.IsShipped(p.Name), []))];
        foreach (var entry in plans)
        {
            var tags = new List<string>();
            if (entry.Shipped)
            {
                tags.Add("shipped");
            }

            if (entry.Plan.Experimental.Count > 0)
            {
                tags.Add("experimental settings on");
            }

            if (entry.UsedBy.Count > 0)
            {
                tags.Add("used by " + string.Join(", ", entry.UsedBy));
            }

            Console.WriteLine($"{entry.Plan.Name,-20} {Describe(entry.Plan)}{(tags.Count > 0 ? $"  ({string.Join("; ", tags)})" : string.Empty)}");
        }

        if (status?.Power is { SessionPlan: { } session } power)
        {
            Console.WriteLine();
            Console.WriteLine($"Now active: {session} for {string.Join(", ", power.Owners)}");
        }

        Console.WriteLine();
        Console.WriteLine("Attach one to a profile (\"power\": { \"mode\": \"Session\", \"plan\": \"boost\" }) or to an app (zsets sets add <app> --power boost).");
        return 0;
    }

    /// <summary><c>zsets power show &lt;plan&gt;</c>: a plan's settings, what each does and today's value in the active plan.</summary>
    /// <param name="name">The plan.</param>
    /// <returns>Exit code.</returns>
    public static int Show(string name)
    {
        var plan = TryStatus()?.PowerPlans?.FirstOrDefault(p => string.Equals(p.Plan.Name, name, StringComparison.OrdinalIgnoreCase))?.Plan
            ?? Catalog.Find(name);
        if (plan is null)
        {
            return Program.Fail($"No zSets power plan named '{name}'. See: zsets power plans");
        }

        Console.WriteLine($"{plan.Name}{(PowerPlanCatalog.IsShipped(plan.Name) ? " (shipped)" : string.Empty)}");
        if (plan.Description.Length > 0)
        {
            Console.WriteLine(plan.Description);
        }

        var power = new Win32PowerControl();
        var active = power.GetActiveScheme();
        Console.WriteLine();
        Console.WriteLine($"{"Setting",-18} {"Plan",5} {"Now",5}  Description");
        foreach (var (id, value) in plan.Resolve())
        {
            var now = active.IsOk ? Value(power.ReadValue(active.Value, id, PowerSource.AC)) : "?";
            var known = PowerSettings.Known.FirstOrDefault(k => k.Id == id);
            var experimental = PowerSettings.Experimental.Contains(id) ? "EXPERIMENTAL: " : string.Empty;
            Console.WriteLine($"{PowerSettings.Name(id),-18} {value,5} {now,5}  {experimental}{known?.Description ?? "(by GUID)"}");
        }

        Console.WriteLine();
        Console.WriteLine($"'Now' is the AC value of the active plan, {ActivePlanText(power)}.");
        return 0;
    }

    /// <summary><c>zsets power save &lt;file.json&gt;</c>: checks a plan file and saves it through the service.</summary>
    /// <param name="file">The plan file.</param>
    /// <returns>Exit code.</returns>
    public static int Save(string file)
    {
        if (!File.Exists(file))
        {
            return Program.Fail($"No file {file}.");
        }

        var plan = PowerPlanJson.Deserialize(File.ReadAllText(file));
        try
        {
            var status = ServiceCommand.Send(ServiceRpc.PowerPlanRequest(1, "savePowerPlan", plan: plan));
            Console.WriteLine($"Saved power plan {plan.Name}: {Describe(plan)}");
            PrintActive(status);
            return 0;
        }
        catch (ServiceRpcException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    /// <summary><c>zsets power delete &lt;plan&gt;</c>: deletes a saved plan through the service.</summary>
    /// <param name="name">The plan.</param>
    /// <returns>Exit code.</returns>
    public static int Delete(string name)
    {
        try
        {
            ServiceCommand.Send(ServiceRpc.PowerPlanRequest(1, "deletePowerPlan", name: name));
            Console.WriteLine($"Deleted power plan {name}.");
            return 0;
        }
        catch (ServiceRpcException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static ServiceStatus? TryStatus()
    {
        try
        {
            return ServiceCommand.Send(ServiceRpc.Request(1, "getStatus"));
        }
        catch (ServiceRpcException)
        {
            return null;
        }
    }

    private static void PrintActive(ServiceStatus status)
    {
        if (status.Power is { SessionPlan: { } session } power)
        {
            Console.WriteLine($"Now active: {session} ({string.Join(", ", power.Settings.Select(s => $"{s.Setting}={s.Value}"))})");
        }
    }

    private static string Describe(PowerPlan plan) =>
        string.Join(", ", plan.Resolve().Select(s => string.Create(Inv, $"{PowerSettings.Name(s.Id)}={s.Value}")));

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
