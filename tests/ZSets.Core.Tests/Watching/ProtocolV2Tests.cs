using System.IO.Pipes;
using System.Text;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.Tests.Policies;
using ZSets.Core.Watching;

namespace ZSets.Core.Tests.Watching;

public sealed class ProtocolV2Tests
{
    private readonly FakeServiceV2 _api = new();

    private T Call<T>(string method, string? name = null, Profile? profile = null, long? since = null, string? client = null) =>
        ServiceRpc.ReadResult<T>(ServiceRpc.Handle(ServiceRpc.RequestV2(1, method, name, profile, since, client), _api, "PC\\gamer"));

    private static Profile Mine(string name = "mine")
    {
        var p = PolicyFixtures.Profile(PolicyKind.Game);
        p.Name = name;
        return p;
    }

    [Fact]
    public void Hello_reports_protocol_2()
    {
        var hello = Call<HelloResult>("hello", client: "test");

        Assert.Equal(2, hello.Protocol);
        Assert.Contains("events", hello.Capabilities);
    }

    [Fact]
    public void Topology_round_trips()
    {
        var topology = Call<Topology.TopologySnapshot>("getTopology");

        Assert.Equal(Fixtures.I7_14700K().CpuSets.Count, topology.CpuSets.Count);
    }

    [Fact]
    public void Save_get_list_and_delete_a_profile_with_the_caller()
    {
        var list = Call<IReadOnlyList<ProfileSummary>>("saveProfile", profile: Mine());

        Assert.Equal("mine", Assert.Single(list).Name);
        Assert.Equal("PC\\gamer", _api.LastCaller);
        Assert.Equal(PolicyKind.Game, Call<Profile>("getProfile", name: "mine").Policy);
        Assert.Empty(Call<IReadOnlyList<ProfileSummary>>("deleteProfile", name: "mine"));
    }

    [Fact]
    public void Plan_returns_a_preview()
    {
        var preview = Call<ProfilePreview>("planProfile", profile: Mine());

        Assert.Equal(3, preview.Processes);
        Assert.Equal([0x100u, 0x101u], preview.GameCpuSetIds);
    }

    [Fact]
    public void Refusals_carry_the_refused_code()
    {
        var ex = Assert.Throws<ServiceRpcException>(() => Call<Profile>("getProfile", name: "nope"));

        Assert.Equal(ServiceRpc.Refused, ex.Code);
        Assert.Contains("nope", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_parameters_are_invalid_params()
    {
        var ex = Assert.Throws<ServiceRpcException>(() => Call<Profile>("getProfile"));

        Assert.Equal(ServiceRpc.InvalidParams, ex.Code);
    }

    [Fact]
    public void Activity_returns_events_after_since()
    {
        _api.PauseApplying();
        _api.ResumeApplying();

        var all = Call<ActivityPage>("getActivity", since: 0).Events;
        var after = Call<ActivityPage>("getActivity", since: all[0].Seq).Events;

        Assert.Equal([ServiceEventKinds.Paused, ServiceEventKinds.Resumed], all.Select(e => e.Kind));
        Assert.Equal(ServiceEventKinds.Resumed, Assert.Single(after).Kind);
    }

    [Fact]
    public void Diagnostics_bytes_round_trip()
    {
        Assert.Equal([0x50, 0x4b, 3, 4], Call<DiagnosticsResult>("exportDiagnostics").Data);
    }

    [Fact]
    public void V1_methods_still_answer_with_the_status()
    {
        Assert.Equal(WatchState.Paused, ServiceRpc.ReadResponse(ServiceRpc.Handle(ServiceRpc.Request(1, "pause"), _api)).State);
        Assert.Equal("9.9", Call<ServiceStatus>("restoreNow").Version);
    }

    [Fact]
    public void Notifications_round_trip_and_other_lines_are_not_notifications()
    {
        var e = new ServiceEvent(5, ServiceEventKinds.Applied, DateTimeOffset.UnixEpoch, "cs2-game", "applied");
        var line = ServiceRpc.Notification(new EventNotification(e, _api.GetStatus()));

        Assert.Equal(e, ServiceRpc.ReadNotification(line)!.Event);
        Assert.Null(ServiceRpc.ReadNotification(ServiceRpc.Handle(ServiceRpc.Request(1, "getStatus"), _api)));
        Assert.Null(ServiceRpc.ReadNotification("not json"));
    }

    [Fact]
    public async Task Subscribe_streams_events_until_the_client_leaves()
    {
        var name = "zsets-test-" + Guid.NewGuid().ToString("N");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serving = Task.Run(
            async () =>
            {
                await server.WaitForConnectionAsync(cts.Token);
                await ServiceRpcSession.ServeAsync(server, _api, "me", cts.Token);
                await server.DisposeAsync();
            },
            cts.Token);

        using (var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await client.ConnectAsync(cts.Token);
            using var reader = new StreamReader(client, Encoding.UTF8, false, 4096, leaveOpen: true);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
            await writer.WriteLineAsync(ServiceRpc.RequestV2(1, "subscribe"));
            Assert.Equal(WatchState.Idle, ServiceRpc.ReadResult<ServiceStatus>(await reader.ReadLineAsync(cts.Token)).State);

            _api.PauseApplying();
            var n = ServiceRpc.ReadNotification(await reader.ReadLineAsync(cts.Token));

            Assert.Equal(ServiceEventKinds.Paused, n!.Event.Kind);
            Assert.Equal(WatchState.Paused, n.Status.State);
        }

        await serving.WaitAsync(cts.Token);
    }
}

public sealed class ActivityLogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("zsets-activity").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Events_survive_a_restart_and_keep_their_numbers()
    {
        var file = Path.Combine(_dir, "activity.jsonl");
        new ActivityLog(file, TimeProvider.System).Add(ServiceEventKinds.Applied, "one", "cs2-game");
        File.AppendAllText(file, "{torn");

        var log = new ActivityLog(file, TimeProvider.System);
        var second = log.Add(ServiceEventKinds.Restored, "two");

        Assert.Equal(2, second.Seq);
        Assert.Equal(["one", "two"], log.Since(0).Select(e => e.Message));
        Assert.Equal("cs2-game", log.Since(0)[0].Profile);
    }

    [Fact]
    public void Keeps_the_newest_and_pages()
    {
        var log = new ActivityLog(null, TimeProvider.System);
        for (var i = 0; i < ActivityLog.Keep + 10; i++)
        {
            log.Add(ServiceEventKinds.Applied, "e");
        }

        Assert.Equal(ActivityLog.PageSize, log.Since(0).Count);
        Assert.Equal(11, log.Since(0)[0].Seq);
        Assert.Empty(log.Since(log.LastSeq));
    }
}

public sealed class ProfileStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("zsets-profiles").FullName;

    private ProfileStore Store => new(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Profile Mine(string name = "mine")
    {
        var p = PolicyFixtures.Profile(PolicyKind.Game);
        p.Name = name;
        return p;
    }

    [Fact]
    public void Saves_finds_lists_and_deletes()
    {
        Store.Save(Mine(), new PowerPlanCatalog());

        Assert.Equal(["mine"], Store.Names());
        Assert.Equal(PolicyKind.Game, Store.Find("mine")!.Policy);
        Store.Delete("mine");
        Assert.Empty(Store.Names());
    }

    [Theory]
    [InlineData("..\\evil")]
    [InlineData("a/b")]
    [InlineData("c:")]
    [InlineData("")]
    [InlineData("name.json")]
    public void Refuses_names_that_are_not_plain(string name)
    {
        Assert.Throws<PolicyException>(() => Store.Save(Mine(name), new PowerPlanCatalog()));
        Assert.Throws<PolicyException>(() => Store.Delete(name));
    }

    [Fact]
    public void Refuses_shipped_names()
    {
        Assert.Throws<PolicyException>(() => Store.Save(Mine("cs2-game"), new PowerPlanCatalog()));
        Assert.Throws<PolicyException>(() => Store.Delete("cs2-game"));
    }

    [Fact]
    public void Refuses_invalid_profiles()
    {
        var p = Mine();
        p.Executables = ["audiodg.exe"];

        Assert.Throws<PolicyException>(() => Store.Save(p, new PowerPlanCatalog()));
        Assert.Empty(Store.Names());
    }

    [Fact]
    public void Refuses_unknown_and_experimental_power_settings_and_missing_plans()
    {
        var unknown = Mine();
        unknown.Power = new PowerRules { Mode = PowerMode.Session, Settings = new Dictionary<string, uint> { ["11111111-1111-1111-1111-111111111111/22222222-2222-2222-2222-222222222222"] = 1 } };
        var idle = Mine();
        idle.Power = new PowerRules { Mode = PowerMode.Session, Settings = new Dictionary<string, uint> { ["IDLEDISABLE"] = 1 } };
        var plan = Mine();
        plan.Power = new PowerRules { Mode = PowerMode.Session, Plan = "nope" };

        Assert.Throws<PolicyException>(() => Store.Save(unknown, new PowerPlanCatalog()));
        Assert.Throws<PolicyException>(() => Store.Save(idle, new PowerPlanCatalog()));
        Assert.Throws<PolicyException>(() => Store.Save(plan, new PowerPlanCatalog()));
    }

    [Fact]
    public void Accepts_a_known_plan()
    {
        var p = Mine();
        p.Power = new PowerRules { Mode = PowerMode.Session, Plan = "boost" };

        Store.Save(p, new PowerPlanCatalog());

        Assert.Equal("boost", Store.Find("mine")!.Power.Plan);
    }
}
