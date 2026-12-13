using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.ProcessSets;
using ZSets.Core.Watching;

namespace ZSets.Core.Tests.Watching;

public sealed class ServiceRpcTests
{
    private sealed class FakeApi : IServiceApi
    {
        public List<string> Profiles { get; } = [];

        public WatchState State { get; set; } = WatchState.Idle;

        public ServiceStatus GetStatus() => new("1.0", State, Profiles, null, [], null, 0, "etw");

        public ServiceStatus SetProfiles(IReadOnlyList<string> profiles)
        {
            if (profiles.Contains("bad"))
            {
                throw new PolicyException("No shipped profile named 'bad'.");
            }

            Profiles.Clear();
            Profiles.AddRange(profiles);
            return GetStatus();
        }

        public ServiceStatus PauseApplying()
        {
            State = WatchState.Paused;
            return GetStatus();
        }

        public ServiceStatus ResumeApplying()
        {
            State = WatchState.Idle;
            return GetStatus();
        }

        public List<ProcessSetRule> Rules { get; } = [];

        private ServiceStatus WithRules() => GetStatus() with
        {
            ProcessSets = new ProcessSetsStatus([.. Rules.Select(r => new ProcessSetRuleStatus(r, true, null, 12, [], [], []))], 0),
        };

        public ServiceStatus SetProcessSet(ProcessSetRule rule)
        {
            if (rule.App == "cs2")
            {
                throw new PolicyException("cs2 is the game of an enabled profile.");
            }

            Rules.RemoveAll(r => r.IsFor(rule.App));
            Rules.Add(rule);
            return WithRules();
        }

        public ServiceStatus RemoveProcessSet(string app)
        {
            Rules.RemoveAll(r => r.IsFor(app));
            return WithRules();
        }

        public ServiceStatus EnableProcessSet(string app, bool enabled)
        {
            var i = Rules.FindIndex(r => r.IsFor(app));
            Rules[i] = Rules[i] with { Enabled = enabled };
            return WithRules();
        }

        public List<PowerPlan> Plans { get; } = [];

        public ServiceStatus SavePowerPlan(PowerPlan plan)
        {
            PowerPlan.Validate(plan);
            Plans.RemoveAll(p => p.Name == plan.Name);
            Plans.Add(plan);
            return GetStatus() with { PowerPlans = [.. Plans.Select(p => new PowerPlanStatus(p, false, []))] };
        }

        public ServiceStatus DeletePowerPlan(string name)
        {
            if (Plans.RemoveAll(p => p.Name == name) == 0)
            {
                throw new PolicyException($"There is no saved power plan named {name}.");
            }

            return GetStatus() with { PowerPlans = [.. Plans.Select(p => new PowerPlanStatus(p, false, []))] };
        }

        public List<InstalledPowerPlanStatus> Installed { get; } = [];

        public byte[]? LastImport { get; private set; }

        public ServiceStatus InstallPowerPlan(string name, bool force)
        {
            if (name == "changed" && !force)
            {
                throw new PolicyException("'zSets · changed' was changed outside zSets; install again with --force to overwrite it.");
            }

            Installed.Add(new InstalledPowerPlanStatus(name, PowerPlanInstaller.WindowsName(name), Guid.NewGuid(), InstalledPlanState.Ok, false, false, DateTime.UnixEpoch));
            return GetStatus() with { InstalledPowerPlans = [.. Installed] };
        }

        public ServiceStatus UninstallPowerPlan(string name)
        {
            Installed.RemoveAll(i => i.Name == name);
            return GetStatus() with { InstalledPowerPlans = [.. Installed] };
        }

        public ServiceStatus ImportPowerPlan(byte[] data, string? name, bool installWhole)
        {
            LastImport = data;
            var suggested = new PowerPlan { Name = name ?? "guide", Settings = new Dictionary<string, uint> { ["HETEROPOLICY"] = 4 } };
            var report = new PowFileReport("Guide plan", [new PowFileSetting("HETEROPOLICY", "Heterogeneous policy in effect", 4, 4, 0, false)], 7, suggested);
            return GetStatus() with { Import = report };
        }

        public ServiceStatus PlanProcessSet(ProcessSetRule rule) =>
            WithRules() with { Preview = new ProcessSetRuleStatus(rule, true, null, 12, [], [new ServiceProcess(8000, "obs64.exe", 1)], []) };
    }

    private readonly FakeApi _api = new();

    private ServiceStatus Roundtrip(string method, IReadOnlyList<string>? profiles = null) =>
        ServiceRpc.ReadResponse(ServiceRpc.Handle(ServiceRpc.Request(7, method, profiles), _api));

    [Fact]
    public void GetStatus_round_trips()
    {
        var status = Roundtrip("getStatus");

        Assert.Equal(WatchState.Idle, status.State);
        Assert.Equal("etw", status.Detection);
    }

    [Fact]
    public void SetProfiles_passes_the_names()
    {
        var status = Roundtrip("setProfiles", ["cs2-game", "cs2-inverse"]);

        Assert.Equal(["cs2-game", "cs2-inverse"], status.Profiles);
    }

    [Fact]
    public void Pause_and_resume()
    {
        Assert.Equal(WatchState.Paused, Roundtrip("pause").State);
        Assert.Equal(WatchState.Idle, Roundtrip("resume").State);
    }

    [Fact]
    public void Refusals_reach_the_client_as_errors()
    {
        var ex = Assert.Throws<ServiceRpcException>(() => Roundtrip("setProfiles", ["bad"]));
        Assert.Contains("bad", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Responses_are_json_rpc_2_with_the_request_id()
    {
        var line = ServiceRpc.Handle("""{"jsonrpc":"2.0","id":3,"method":"getStatus"}""", _api);

        Assert.StartsWith("""{"jsonrpc":"2.0","id":3,"result":""", line, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', line);
    }

    [Theory]
    [InlineData("not json", ServiceRpc.InvalidRequest)]
    [InlineData("""{"jsonrpc":"1.0","id":1,"method":"getStatus"}""", ServiceRpc.InvalidRequest)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"format"}""", ServiceRpc.MethodNotFound)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"setProfiles"}""", ServiceRpc.InvalidParams)]
    public void Bad_requests_get_error_codes(string request, int code)
    {
        var line = ServiceRpc.Handle(request, _api);

        Assert.Contains($"\"code\":{code}", line, StringComparison.Ordinal);
        Assert.Throws<ServiceRpcException>(() => ServiceRpc.ReadResponse(line));
    }

    [Fact]
    public void Empty_answer_is_an_error()
    {
        Assert.Throws<ServiceRpcException>(() => ServiceRpc.ReadResponse(null));
    }

    [Fact]
    public void Config_round_trips_and_rejects_unknown_members()
    {
        var config = new ServiceConfig { Profiles = ["cs2-game"], Paused = true };

        var back = ServiceConfigJson.Deserialize(ServiceConfigJson.Serialize(config));

        Assert.Equal(["cs2-game"], back.Profiles);
        Assert.True(back.Paused);
        Assert.Throws<PolicyException>(() => ServiceConfigJson.Deserialize("""{"schemaVersion":1,"profile":["x"]}"""));
        Assert.Throws<PolicyException>(() => ServiceConfigJson.Deserialize("""{"schemaVersion":4}"""));
    }

    [Fact]
    public void Config_schema_1_still_loads_and_rules_round_trip()
    {
        var old = ServiceConfigJson.Deserialize("""{"schemaVersion":1,"profiles":["cs2-game"],"paused":false}""");
        Assert.Equal(ServiceConfig.CurrentSchemaVersion, old.SchemaVersion);
        Assert.Empty(old.ProcessSets);

        var config = old with
        {
            ProcessSets =
            [
                new ProcessSetRule { App = "obs64" },
                new ProcessSetRule { App = "chrome", Cores = ProcessSetCores.Custom(new GameCores { PerformanceCores = false, EfficiencyClusters = 1 }), Children = false },
            ],
        };
        var text = ServiceConfigJson.Serialize(config);
        var back = ServiceConfigJson.Deserialize(text);

        Assert.Contains("\"cores\": \"efficiency\"", text, StringComparison.Ordinal);
        Assert.Equal(CoreTarget.Efficiency, back.ProcessSets[0].Cores.Target);
        Assert.Equal(1, back.ProcessSets[1].Cores.Layout!.EfficiencyClusters);
        Assert.False(back.ProcessSets[1].Children);
        Assert.Throws<PolicyException>(() => ServiceConfigJson.Deserialize("""{"schemaVersion":2,"processSets":[{"app":"audiodg"}]}"""));
    }

    private ServiceStatus Send(string request) => ServiceRpc.ReadResponse(ServiceRpc.Handle(request, _api));

    [Fact]
    public void Process_set_methods_round_trip()
    {
        var rule = new ProcessSetRule { App = "obs64", Cores = ProcessSetCores.Performance };

        var set = Send(ServiceRpc.ProcessSetRequest(1, "setProcessSet", rule));
        Assert.Equal(CoreTarget.Performance, Assert.Single(set.ProcessSets!.Rules).Rule.Cores.Target);

        var off = Send(ServiceRpc.ProcessSetRequest(2, "enableProcessSet", app: "obs64", enabled: false));
        Assert.False(off.ProcessSets!.Rules[0].Rule.Enabled);

        var plan = Send(ServiceRpc.ProcessSetRequest(3, "planProcessSet", rule));
        Assert.Equal(8000, Assert.Single(plan.Preview!.Processes).Id);

        var removed = Send(ServiceRpc.ProcessSetRequest(4, "removeProcessSet", app: "obs64"));
        Assert.Empty(removed.ProcessSets!.Rules);
    }

    [Fact]
    public void Power_plan_methods_round_trip()
    {
        var plan = new PowerPlan { Name = "boost-noidle", Settings = new Dictionary<string, uint> { ["HETEROPOLICY"] = 4 }, Experimental = new Dictionary<string, uint> { ["IDLEDISABLE"] = 1 } };

        var saved = Send(ServiceRpc.PowerPlanRequest(1, "savePowerPlan", plan: plan));
        var back = Assert.Single(saved.PowerPlans!).Plan;
        Assert.Equal(1u, back.Experimental["IDLEDISABLE"]);
        Assert.Equal(4u, back.Settings["HETEROPOLICY"]);

        Assert.Empty(Send(ServiceRpc.PowerPlanRequest(2, "deletePowerPlan", name: "boost-noidle")).PowerPlans!);
        Assert.Throws<ServiceRpcException>(() => Send(ServiceRpc.PowerPlanRequest(3, "deletePowerPlan", name: "boost-noidle")));
        Assert.Contains($"{ServiceRpc.InvalidParams}", ServiceRpc.Handle(ServiceRpc.PowerPlanRequest(4, "savePowerPlan"), _api), StringComparison.Ordinal);
        Assert.Contains("\"power\":\"boost\"", ServiceRpc.ProcessSetRequest(5, "setProcessSet", new ProcessSetRule { App = "handbrake", Power = "boost" }), StringComparison.Ordinal);
        Assert.DoesNotContain("\"power\"", ServiceRpc.ProcessSetRequest(6, "setProcessSet", new ProcessSetRule { App = "obs64" }), StringComparison.Ordinal);
    }

    [Fact]
    public void Install_uninstall_and_import_round_trip()
    {
        var installed = Send(ServiceRpc.PowerPlanRequest(1, "installPowerPlan", name: "boost"));
        var one = Assert.Single(installed.InstalledPowerPlans!);
        Assert.Equal("zSets · boost", one.WindowsName);
        Assert.Equal(InstalledPlanState.Ok, one.State);

        var refused = Assert.Throws<ServiceRpcException>(() => Send(ServiceRpc.PowerPlanRequest(2, "installPowerPlan", name: "changed")));
        Assert.Contains("--force", refused.Message, StringComparison.Ordinal);
        Assert.Equal(2, Send(ServiceRpc.PowerPlanRequest(3, "installPowerPlan", name: "changed", force: true)).InstalledPowerPlans!.Count);
        Assert.Single(Send(ServiceRpc.PowerPlanRequest(4, "uninstallPowerPlan", name: "boost")).InstalledPowerPlans!);

        byte[] data = [0x72, 0x65, 0x67, 0x66, 0, 1, 2, 255];
        var import = Send(ServiceRpc.ImportRequest(5, data, "mine")).Import!;
        Assert.Equal(data, _api.LastImport);
        Assert.Equal(7, import.OtherChanged);
        Assert.Equal("mine", import.Suggested!.Name);
        Assert.True(Assert.Single(import.Known).Differs);
        Assert.Contains($"{ServiceRpc.InvalidParams}", ServiceRpc.Handle(ServiceRpc.ImportRequest(6, []), _api), StringComparison.Ordinal);
    }

    [Fact]
    public void Config_schema_3_keeps_installed_plans()
    {
        var scheme = Guid.NewGuid();
        var config = new ServiceConfig
        {
            InstalledPowerPlans = [new InstalledPowerPlan { Name = "boost", Scheme = scheme, Written = new Dictionary<string, uint> { ["a/b"] = 4 } }],
        };

        var back = ServiceConfigJson.Deserialize(ServiceConfigJson.Serialize(config));

        Assert.Equal(3, back.SchemaVersion);
        Assert.Equal(scheme, Assert.Single(back.InstalledPowerPlans).Scheme);
        Assert.Equal(4u, back.InstalledPowerPlans[0].Written["a/b"]);
        Assert.Empty(ServiceConfigJson.Deserialize("""{"schemaVersion":2}""").InstalledPowerPlans);
    }

    [Fact]
    public void Process_set_refusals_and_missing_parameters_are_errors()
    {
        var refused = Assert.Throws<ServiceRpcException>(() => Send(ServiceRpc.ProcessSetRequest(1, "setProcessSet", new ProcessSetRule { App = "cs2" })));
        Assert.Contains("game of an enabled profile", refused.Message, StringComparison.Ordinal);

        Assert.Contains($"{ServiceRpc.InvalidParams}", ServiceRpc.Handle(ServiceRpc.ProcessSetRequest(2, "enableProcessSet", app: "obs64"), _api), StringComparison.Ordinal);
        Assert.Contains($"{ServiceRpc.InvalidParams}", ServiceRpc.Handle(ServiceRpc.ProcessSetRequest(3, "removeProcessSet"), _api), StringComparison.Ordinal);
    }
}
