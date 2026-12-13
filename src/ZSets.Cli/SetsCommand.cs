using ZSets.Core.Policies;
using ZSets.Core.ProcessSets;
using ZSets.Core.Watching;

namespace ZSets.Cli;

/// <summary><c>zsets sets ...</c>: Process Sets rules, kept by the zSets service (ADR-0019).</summary>
internal static class SetsCommand
{
    public static int Run(string[] args)
    {
        try
        {
            return args switch
            {
                [] or ["list"] => List(ServiceCommand.Send(ServiceRpc.Request(1, "getStatus"))),
                ["add", var app, .. var options] => Add(app, options),
                ["remove", var app] => Show(ServiceCommand.Send(ServiceRpc.ProcessSetRequest(1, "removeProcessSet", app: app)), $"Removed the rule for {app}; its processes are back to what they had."),
                ["enable", var app] => Show(ServiceCommand.Send(ServiceRpc.ProcessSetRequest(1, "enableProcessSet", app: app, enabled: true)), app),
                ["disable", var app] => Show(ServiceCommand.Send(ServiceRpc.ProcessSetRequest(1, "enableProcessSet", app: app, enabled: false)), app),
                ["plan", var app, .. var options] => Plan(app, options),
                _ => Program.Fail($"Unknown sets command: {string.Join(' ', args)}. See: zsets --help"),
            };
        }
        catch (ServiceRpcException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static int List(ServiceStatus status)
    {
        Console.Write(ProcessSetReport.Format(status.ProcessSets ?? new ProcessSetsStatus([], 0)));
        if (status.State == WatchState.Paused)
        {
            Console.WriteLine("The service is paused: nothing is applied until zsets service resume.");
        }

        return 0;
    }

    private static int Add(string app, string[] options)
    {
        if (ParseRule(app, options) is not { } rule)
        {
            return 1;
        }

        return Show(ServiceCommand.Send(ServiceRpc.ProcessSetRequest(1, "setProcessSet", rule)), app);
    }

    private static int Plan(string app, string[] options)
    {
        if (ParseRule(app, options) is not { } rule)
        {
            return 1;
        }

        var status = ServiceCommand.Send(ServiceRpc.ProcessSetRequest(1, "planProcessSet", rule));
        Console.WriteLine("Dry run: nothing was changed.");
        if (status.Preview is { } preview)
        {
            Console.Write(ProcessSetReport.Format(preview));
        }

        return 0;
    }

    private static int Show(ServiceStatus status, string app)
    {
        var rule = status.ProcessSets?.Rules.FirstOrDefault(r => r.Rule.IsFor(app));
        if (rule is null)
        {
            Console.WriteLine(app);
            return 0;
        }

        Console.Write(ProcessSetReport.Format(rule));
        return 0;
    }

    private static ProcessSetRule? ParseRule(string app, string[] options)
    {
        var rule = new ProcessSetRule { App = app };
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--cores" when i + 1 < options.Length:
                    rule.Cores = ParseCores(options[++i]);
                    break;
                case "--no-children":
                    rule.Children = false;
                    break;
                case "--disabled":
                    rule.Enabled = false;
                    break;
                case "--power" when i + 1 < options.Length:
                    rule.Power = options[++i];
                    break;
                default:
                    Program.Fail($"Unknown option for sets: {options[i]}");
                    return null;
            }
        }

        ProcessSetRule.Validate(rule);
        return rule;
    }

    private static ProcessSetCores ParseCores(string value) => value.ToUpperInvariant() switch
    {
        "EFFICIENCY" or "E" => ProcessSetCores.Efficiency,
        "PERFORMANCE" or "P" => ProcessSetCores.Performance,
        _ when File.Exists(value) => ProcessSetJson.ParseLayout(File.ReadAllText(value)),
        _ => throw new PolicyException($"--cores takes efficiency, performance or a layout .json file; {value} is none of them."),
    };
}
