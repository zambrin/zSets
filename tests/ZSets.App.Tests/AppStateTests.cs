using ZSets.App.ViewModels;
using ZSets.Client;
using ZSets.Core.Watching;

namespace ZSets.App.Tests;

public sealed class AppStateTests
{
    private readonly FakeClient _client = new();

    private AppState Started(IUiDispatcher? ui = null, Func<bool>? installed = null)
    {
        var state = new AppState(_client, ui ?? new InlineDispatcher(), installed);
        state.Start();
        return state;
    }

    [Fact]
    public void Start_starts_the_client_loop()
    {
        Started();

        Assert.True(_client.Started);
    }

    [Fact]
    public void Connect_loads_status_topology_and_profiles()
    {
        var state = Started();

        _client.Connect();

        Assert.Equal(ConnectionState.Connected, state.Connection);
        Assert.True(state.HasConnected);
        Assert.Equal("1.2.3", state.Status?.Version);
        Assert.Equal("Intel(R) Core(TM) i7-14700K", state.Topology?.ProcessorName);
        Assert.Equal("cs2-game-power", Assert.Single(state.Profiles).Name);
    }

    [Fact]
    public void A_service_older_than_protocol_2_gets_no_v2_calls()
    {
        _client.Hello = new("0.9", 1, []);
        var state = Started();

        _client.Connect();

        Assert.Null(state.Topology);
        Assert.Empty(state.Profiles);
        Assert.DoesNotContain("getTopology", _client.Calls);
        Assert.DoesNotContain("listProfiles", _client.Calls);
        Assert.True(state.ServiceIsOld);
    }

    [Fact]
    public void Unreachable_before_any_connect_means_the_service_is_missing()
    {
        var state = Started();

        _client.SetState(ConnectionState.Unreachable);

        Assert.True(state.ServiceMissing);
    }

    [Fact]
    public void Losing_the_service_after_a_connect_is_not_missing()
    {
        var state = Started();
        _client.Connect();

        _client.SetState(ConnectionState.Unreachable);

        Assert.False(state.ServiceMissing);
        Assert.Equal(ConnectionState.Unreachable, state.Connection);
    }

    [Theory]
    [InlineData(ServiceEventKinds.ProfilesChanged)]
    [InlineData(ServiceEventKinds.ProfileSaved)]
    [InlineData(ServiceEventKinds.ProfileDeleted)]
    public void Profile_events_reload_the_profiles(string kind)
    {
        var state = Started();
        _client.Connect();
        _client.Profiles.Add(TestData.Summary("mine", enabled: false));

        _client.Raise(kind, TestData.Status());

        Assert.Equal(2, state.Profiles.Count);
    }

    [Fact]
    public void Every_event_updates_the_status()
    {
        var state = Started();
        _client.Connect();

        _client.Raise(ServiceEventKinds.Paused, TestData.Status(WatchState.Paused));

        Assert.Equal(WatchState.Paused, state.Status?.State);
    }

    [Fact]
    public void An_active_game_loads_its_cores_and_a_restore_clears_them()
    {
        var state = Started();
        _client.Connect();

        _client.Raise(ServiceEventKinds.Applied, TestData.Status(WatchState.Active, "cs2-game-power"), "cs2-game-power");

        Assert.Equal([256u, 257u], state.GameCpuSetIds.Order());
        _client.Raise(ServiceEventKinds.Restored, TestData.Status());
        Assert.Empty(state.GameCpuSetIds);
    }

    [Fact]
    public void Connecting_while_a_game_runs_loads_its_cores()
    {
        var state = Started();

        _client.Connect(TestData.Status(WatchState.Active, "cs2-game-power"));

        Assert.NotEmpty(state.GameCpuSetIds);
    }

    [Fact]
    public void A_failed_call_is_reported_not_thrown()
    {
        var state = Started();
        _client.Fail = new ServiceRpcException("boom");

        _client.Connect();

        Assert.Equal("boom", state.LastError);
    }

    [Fact]
    public void Changes_reach_the_state_only_through_the_dispatcher()
    {
        var ui = new QueueDispatcher();
        var state = Started(ui);

        _client.Connect();

        Assert.Null(state.Status);
        ui.Drain();
        Assert.NotNull(state.Status);
    }

    [Fact]
    public void Load_samples_keep_the_latest_per_processor_and_a_bounded_total_history()
    {
        var state = Started();

        for (var i = 0; i < AppState.HistoryLength + 5; i++)
        {
            state.AddLoad([new ProcessorLoad(0, 0, 10), new ProcessorLoad(0, 1, 30)]);
        }

        Assert.Equal(AppState.HistoryLength, state.TotalHistory.Count);
        Assert.Equal(20, state.TotalHistory[^1]);
        Assert.Equal(30, state.Loads[new(0, 1)]);
    }

    [Fact]
    public void A_v1_service_that_only_sends_status_events_is_old_and_gets_no_v2_calls()
    {
        _client.Hello = new("0.9", 1, []);
        var state = Started();

        // ZSetsClient's v1 fallback polls and raises "status" events only, never "connected".
        _client.SetState(ConnectionState.Connected);
        _client.Raise("status", TestData.Status(WatchState.Active, "cs2-game-power"));

        Assert.True(state.ServiceIsOld);
        Assert.DoesNotContain("getProfile", _client.Calls);
        Assert.Null(state.LastError);
    }

    [Fact]
    public void A_reconnect_to_an_older_service_drops_the_v2_hello()
    {
        var state = Started();
        _client.Connect();

        _client.Hello = new("0.9", 1, []);
        _client.SetState(ConnectionState.Unreachable);
        _client.SetState(ConnectionState.Connected);
        _client.Raise("status", TestData.Status());

        Assert.True(state.ServiceIsOld);
    }

    [Fact]
    public void An_installed_service_that_does_not_answer_yet_is_not_missing()
    {
        var state = Started(installed: () => true);

        _client.SetState(ConnectionState.Unreachable);

        Assert.False(state.ServiceMissing);
        Assert.True(state.ServiceInstalled);
    }

    [Fact]
    public void A_status_from_a_command_does_not_replace_a_newer_pushed_one()
    {
        var state = Started();
        _client.Connect();
        var stale = TestData.Status();
        var ticket = state.BeginCommand();

        _client.Raise(ServiceEventKinds.Applied, TestData.Status(WatchState.Active, "cs2-game-power"), "cs2-game-power");
        state.ApplyStatus(stale, ticket);

        Assert.Equal(WatchState.Active, state.Status?.State);
    }

    [Fact]
    public void A_status_from_a_command_applies_when_nothing_newer_arrived()
    {
        var state = Started();
        _client.Connect();
        var ticket = state.BeginCommand();

        state.ApplyStatus(TestData.Status(WatchState.Paused), ticket);

        Assert.Equal(WatchState.Paused, state.Status?.State);
    }

    [Fact]
    public void A_successful_reload_clears_the_last_error()
    {
        var state = Started();
        _client.Fail = new ServiceRpcException("boom");
        _client.Connect();
        _client.Fail = null;

        _client.Raise(ServiceEventKinds.ProfilesChanged, TestData.Status());

        Assert.Null(state.LastError);
    }

    [Fact]
    public async Task Auto_is_refused_until_the_status_is_known()
    {
        var state = Started();

        var error = await state.SetAutoAsync("mine", true);

        Assert.NotNull(error);
        Assert.Empty(_client.SetProfilesCalls);
    }

    [Fact]
    public async Task Quick_auto_changes_build_on_each_other()
    {
        var state = Started();
        _client.Connect(TestData.Status(profiles: []));
        _client.SetProfilesGate = new TaskCompletionSource();

        var first = state.SetAutoAsync("a", true);
        var second = state.SetAutoAsync("b", true);
        _client.SetProfilesGate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(["a"], _client.SetProfilesCalls[0]);
        Assert.Equal(["b", "a"], _client.SetProfilesCalls[1]);
        Assert.True(state.IsAuto("a"));
        Assert.True(state.IsAuto("b"));
    }

    [Fact]
    public async Task A_failed_auto_change_is_forgotten()
    {
        var state = Started();
        _client.Connect(TestData.Status(profiles: []));
        _client.Fail = new ServiceRpcException("down");

        Assert.Equal("down", await state.SetAutoAsync("a", true));
        _client.Fail = null;
        await state.SetAutoAsync("b", true);

        Assert.Equal(["b"], _client.SetProfilesCalls[^1]);
    }

    [Fact]
    public async Task Work_run_on_the_ui_thread_passes_on_its_result_and_its_failure()
    {
        var ui = new QueueDispatcher();
        var state = Started(ui);

        var ok = state.OnUiAsync(() => Task.FromResult(7));
        var bad = state.OnUiAsync<int>(() => Task.FromException<int>(new InvalidOperationException("boom")));
        ui.Drain();

        Assert.Equal(7, await ok);
        await Assert.ThrowsAsync<InvalidOperationException>(() => bad);
    }
}

