using ZSets.App.ViewModels;
using ZSets.Client;
using ZSets.Core.Watching;

namespace ZSets.App.Tests;

public sealed class HomeViewModelTests
{
    private readonly FakeClient _client = new();
    private readonly AppState _state;
    private readonly HomeViewModel _home;

    public HomeViewModelTests()
    {
        _state = new AppState(_client, new InlineDispatcher());
        _home = new HomeViewModel(_state);
        _state.Start();
    }

    [Fact]
    public void Before_the_first_connect_it_says_connecting()
    {
        Assert.Equal(StatusSeverity.Informational, _home.BannerSeverity);
        Assert.Equal("Connecting to the zSets service", _home.BannerTitle);
    }

    [Fact]
    public void A_missing_service_is_an_error()
    {
        _client.SetState(ConnectionState.Unreachable);

        Assert.Equal(StatusSeverity.Error, _home.BannerSeverity);
        Assert.Equal("The zSets service is not installed", _home.BannerTitle);
    }

    [Fact]
    public void A_lost_service_is_an_error_that_retries()
    {
        _client.Connect();
        _client.SetState(ConnectionState.Unreachable);

        Assert.Equal(StatusSeverity.Error, _home.BannerSeverity);
        Assert.Equal("The zSets service is not reachable", _home.BannerTitle);
    }

    [Fact]
    public void Idle_with_games_on_auto_is_ready()
    {
        _client.Connect();

        Assert.Equal(StatusSeverity.Informational, _home.BannerSeverity);
        Assert.Equal("Ready", _home.BannerTitle);
        Assert.Contains("1 game", _home.BannerMessage, StringComparison.Ordinal);
        Assert.False(_home.IsGameActive);
    }

    [Fact]
    public void Idle_without_games_on_auto_says_what_to_do()
    {
        _client.Connect(TestData.Status(profiles: []));

        Assert.Equal("No game is set to Auto", _home.BannerTitle);
    }

    [Fact]
    public void An_active_game_is_success_with_the_now_playing_card()
    {
        _client.Connect(TestData.Status(WatchState.Active, "cs2-game-power"));

        Assert.Equal(StatusSeverity.Success, _home.BannerSeverity);
        Assert.Equal("Optimizing cs2-game-power", _home.BannerTitle);
        Assert.True(_home.IsGameActive);
        Assert.Equal("cs2-game-power", _home.NowPlayingTitle);
        Assert.Contains("cs2.exe", _home.NowPlayingDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void Paused_is_a_warning()
    {
        _client.Connect(TestData.Status(WatchState.Paused));

        Assert.Equal(StatusSeverity.Warning, _home.BannerSeverity);
        Assert.True(_home.IsPaused);
    }

    [Fact]
    public void An_old_service_asks_for_an_update()
    {
        _client.Hello = new("0.9", 1, []);
        _client.Connect();

        Assert.Equal(StatusSeverity.Warning, _home.BannerSeverity);
        Assert.Equal("Update the zSets service", _home.BannerTitle);
    }

    [Fact]
    public async Task Pause_and_resume_go_to_the_service_and_update_the_state()
    {
        _client.Connect();

        await _home.PauseCommand.ExecuteAsync(null);
        Assert.True(_home.IsPaused);
        await _home.ResumeCommand.ExecuteAsync(null);

        Assert.False(_home.IsPaused);
        Assert.Equal(["pause", "resume"], _client.Calls.Where(c => c is "pause" or "resume"));
    }

    [Fact]
    public async Task Restore_now_goes_to_the_service()
    {
        _client.Connect(TestData.Status(WatchState.Active, "cs2-game-power"));

        await _home.RestoreNowCommand.ExecuteAsync(null);

        Assert.Contains("restoreNow", _client.Calls);
    }

    [Fact]
    public async Task A_failed_command_shows_its_error()
    {
        _client.Connect();
        _client.Fail = new ServiceRpcException("nope");

        await _home.PauseCommand.ExecuteAsync(null);

        Assert.Equal("nope", _home.ErrorText);
    }

    [Fact]
    public void The_core_map_follows_topology_load_and_game()
    {
        _client.Connect(TestData.Status(WatchState.Active, "cs2-game-power"));
        var first = _client.Topology.CpuSets[0];
        _client.Preview = new("plan", 1, [first.Id], []);
        _client.Raise(ServiceEventKinds.Applied, TestData.Status(WatchState.Active, "cs2-game-power"));

        _state.AddLoad([new ProcessorLoad(first.Group, first.LogicalProcessorIndex, 100)]);

        Assert.Equal(2, _home.CoreGroups.Count);
        Assert.Equal(CoreOwner.Game, _home.CoreGroups[0].Tiles[0].Owner);
        Assert.Equal(50, _home.CoreGroups[0].Tiles[0].Load);
    }

    [Fact]
    public void The_chart_shows_the_chosen_window()
    {
        for (var i = 0; i < 100; i++)
        {
            _state.AddLoad([new ProcessorLoad(0, 0, i)]);
        }

        Assert.Equal(60, _home.ChartPoints.Count);
        Assert.Equal(99, _home.ChartPoints[^1]);
        _home.ChartWindow = ChartWindow.TenMinutes;
        Assert.Equal(100, _home.ChartPoints.Count);
        Assert.Equal(99, _home.CpuNow);
    }

    [Fact]
    public async Task A_pushed_event_during_a_command_wins_over_its_reply()
    {
        _client.Connect();
        _client.OnCall = name =>
        {
            if (name == "resume")
            {
                _client.Raise(ServiceEventKinds.Applied, TestData.Status(WatchState.Active, "cs2-game-power"), "cs2-game-power");
            }
        };

        await _home.ResumeCommand.ExecuteAsync(null);

        Assert.True(_home.IsGameActive);
    }

    [Fact]
    public void A_failed_background_load_shows_as_the_error()
    {
        _client.Fail = new ServiceRpcException("cannot read topology");

        _client.Connect();

        Assert.Equal("cannot read topology", _home.ErrorText);
    }

    [Fact]
    public void An_installed_service_that_does_not_answer_says_it_is_starting()
    {
        var state = new AppState(_client, new InlineDispatcher(), () => true);
        var home = new HomeViewModel(state);
        state.Start();

        _client.SetState(ConnectionState.Unreachable);

        Assert.Equal("The zSets service is not answering", home.BannerTitle);
    }
}
