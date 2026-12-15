using ZSets.App.ViewModels;
using ZSets.Client;
using ZSets.Core.Watching;

namespace ZSets.App.Tests;

public sealed class ActivityViewModelTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 20, 0, 0, TimeSpan.Zero);
    private readonly FakeClient _client = new();
    private readonly FakeSaver _saver = new();
    private readonly AppState _state;
    private readonly ActivityViewModel _activity;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "zsets-activity-" + Guid.NewGuid().ToString("N"));

    public ActivityViewModelTests()
    {
        Directory.CreateDirectory(_folder);
        _state = new AppState(_client, new InlineDispatcher());
        _activity = new ActivityViewModel(_state, _saver);
        _state.Start();
        _client.Connect();
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Opening_the_page_loads_every_page_of_the_log_newest_first()
    {
        for (var i = 0; i < 620; i++)
        {
            _client.Log(ServiceEventKinds.ProfilesChanged, push: false);
        }

        await _activity.ActivateAsync();

        Assert.Equal([0L, 500L], _client.ActivityCalls);
        Assert.Equal(620, _activity.Changes.Count);
        Assert.Equal(620, _activity.Changes[0].Seq);
        Assert.Equal(1, _activity.Changes[^1].Seq);
        Assert.False(_activity.IsEmpty);
    }

    [Fact]
    public async Task Opening_the_page_again_does_not_reload()
    {
        await _activity.ActivateAsync();
        await _activity.ActivateAsync();

        Assert.Single(_client.ActivityCalls);
        Assert.True(_activity.IsEmpty);
    }

    [Theory]
    [InlineData(ServiceEventKinds.Applied, "cs2-zsets", "Optimized cs2-zsets", ActivityTone.Success)]
    [InlineData(ServiceEventKinds.Restored, "cs2-zsets", "Undone: cs2-zsets", ActivityTone.Neutral)]
    [InlineData(ServiceEventKinds.Paused, null, "Paused", ActivityTone.Warning)]
    [InlineData(ServiceEventKinds.Resumed, null, "Resumed", ActivityTone.Neutral)]
    [InlineData(ServiceEventKinds.ProfilesChanged, null, "Games on Auto changed", ActivityTone.Neutral)]
    [InlineData(ServiceEventKinds.ProfileSaved, "cs2-zsets", "Saved cs2-zsets", ActivityTone.Neutral)]
    [InlineData(ServiceEventKinds.ProfileDeleted, "cs2-zsets", "Deleted cs2-zsets", ActivityTone.Neutral)]
    [InlineData(ServiceEventKinds.ProcessSetsChanged, null, "Apps changed", ActivityTone.Neutral)]
    [InlineData(ServiceEventKinds.PowerPlansChanged, null, "Power plans changed", ActivityTone.Neutral)]
    [InlineData(ServiceEventKinds.Problem, null, "Something went wrong", ActivityTone.Error)]
    [InlineData("future", null, "future", ActivityTone.Neutral)]
    public async Task Each_kind_has_a_plain_title(string kind, string? profile, string title, ActivityTone tone)
    {
        _client.Log(kind, profile, push: false);

        await _activity.ActivateAsync();

        var row = Assert.Single(_activity.Changes);
        Assert.Equal(title, row.Title);
        Assert.Equal(tone, row.Tone);
        Assert.Equal($"{kind} {profile}".Trim(), row.Message);
    }

    [Fact]
    public async Task Live_events_go_on_top_once_the_page_was_opened()
    {
        _client.Log(ServiceEventKinds.Paused);
        Assert.Empty(_activity.Changes);

        await _activity.ActivateAsync();
        var resumed = _client.Log(ServiceEventKinds.Resumed);

        Assert.Equal([2L, 1L], _activity.Changes.Select(c => c.Seq));
        Assert.Single(_client.ActivityCalls);

        _client.Raise(resumed.Kind, TestData.Status());
        Assert.Equal(2, _activity.Changes.Count);
    }

    [Fact]
    public async Task A_missed_event_fetches_what_is_missing()
    {
        await _activity.ActivateAsync();
        _client.Log(ServiceEventKinds.Paused, push: false);
        _client.Log(ServiceEventKinds.Resumed);

        Assert.Equal([0L, 0L], _client.ActivityCalls);
        Assert.Equal([2L, 1L], _activity.Changes.Select(c => c.Seq));
    }

    [Fact]
    public async Task A_reconnect_reloads_the_whole_log()
    {
        _client.Log(ServiceEventKinds.Paused, push: false);
        await _activity.ActivateAsync();

        // The service was reinstalled: its log starts again at 1.
        _client.Activity.Clear();
        _client.Log(ServiceEventKinds.Resumed, push: false);
        _client.Connect();

        Assert.Equal("Resumed", Assert.Single(_activity.Changes).Title);
    }

    [Fact]
    public async Task Only_the_newest_events_the_service_keeps_are_shown()
    {
        for (var i = 0; i < ActivityLog.Keep + 5; i++)
        {
            _client.Log(ServiceEventKinds.ProfilesChanged, push: false);
        }

        await _activity.ActivateAsync();
        _client.Log(ServiceEventKinds.Paused);

        Assert.Equal(ActivityLog.Keep, _activity.Changes.Count);
        Assert.Equal(ActivityLog.Keep + 6, _activity.Changes[0].Seq);
    }

    [Fact]
    public async Task Sessions_pair_applied_and_restored_newest_first()
    {
        _client.Log(ServiceEventKinds.Applied, "cs2-zsets", T0, push: false);
        _client.Log(ServiceEventKinds.Restored, "cs2-zsets", T0.AddMinutes(30), push: false);
        _client.Log(ServiceEventKinds.Applied, "valorant-zsets", T0.AddMinutes(40), push: false);
        _client.Raise("applied", TestData.Status(WatchState.Active, "valorant-zsets"));

        await _activity.ActivateAsync();

        Assert.Equal(
            [new GameSession("valorant-zsets", T0.AddMinutes(40), null), new GameSession("cs2-zsets", T0, T0.AddMinutes(30))],
            _activity.Sessions);
        Assert.True(_activity.Sessions[0].IsRunning);
        Assert.Equal(TimeSpan.FromMinutes(30), _activity.Sessions[1].Duration);
    }

    [Fact]
    public async Task A_session_the_service_never_closed_is_unfinished_not_running()
    {
        // Power loss: no "restored" for the first run; the service recovered its journal at the next start.
        _client.Log(ServiceEventKinds.Applied, "cs2-zsets", T0, push: false);
        _client.Log(ServiceEventKinds.Applied, "cs2-zsets", T0.AddHours(5), push: false);
        _client.Log(ServiceEventKinds.Restored, "cs2-zsets", T0.AddHours(6), push: false);
        _client.Log(ServiceEventKinds.Applied, "valorant-zsets", T0.AddHours(7), push: false);

        await _activity.ActivateAsync();

        Assert.Equal(
            [
                new GameSession("valorant-zsets", T0.AddHours(7), null, Unfinished: true),
                new GameSession("cs2-zsets", T0.AddHours(5), T0.AddHours(6)),
                new GameSession("cs2-zsets", T0, null, Unfinished: true),
            ],
            _activity.Sessions);
        Assert.All(_activity.Sessions, s => Assert.False(s.IsRunning));
        Assert.Null(_activity.Sessions[0].Duration);
    }

    [Fact]
    public async Task Sessions_follow_the_status_when_the_game_ends()
    {
        _client.Log(ServiceEventKinds.Applied, "cs2-zsets", T0, push: false);
        _client.Raise("applied", TestData.Status(WatchState.Active, "cs2-zsets"));
        await _activity.ActivateAsync();
        Assert.True(Assert.Single(_activity.Sessions).IsRunning);

        _client.Log(ServiceEventKinds.Restored, "cs2-zsets", T0.AddMinutes(9));

        Assert.Equal(new GameSession("cs2-zsets", T0, T0.AddMinutes(9)), Assert.Single(_activity.Sessions));
    }

    [Fact]
    public async Task Pausing_ends_the_running_session()
    {
        _client.Log(ServiceEventKinds.Applied, "cs2-zsets", T0, push: false);
        await _activity.ActivateAsync();

        _client.Log(ServiceEventKinds.Paused, at: T0.AddMinutes(5));

        Assert.Equal(new GameSession("cs2-zsets", T0, T0.AddMinutes(5)), Assert.Single(_activity.Sessions));
    }

    [Fact]
    public async Task A_failed_load_says_so_and_the_next_one_clears_it()
    {
        _client.Fail = new ServiceRpcException("boom");
        await _activity.ActivateAsync();
        Assert.Equal("boom", _activity.ErrorText);

        _client.Fail = null;
        await _activity.ActivateAsync();
        Assert.Null(_activity.ErrorText);
    }

    [Fact]
    public async Task Export_saves_the_service_zip_where_the_user_picks()
    {
        _saver.Path = Path.Combine(_folder, "picked.zip");

        await _activity.ExportCommand.ExecuteAsync(null);

        Assert.Equal("zsets-diag.zip", _saver.Suggested);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(_saver.Path, TestContext.Current.CancellationToken));
        Assert.Equal($"Saved to {_saver.Path}", _activity.ExportText);
    }

    [Fact]
    public async Task Cancelling_the_picker_saves_nothing()
    {
        _saver.Path = null;

        await _activity.ExportCommand.ExecuteAsync(null);

        Assert.Null(_activity.ExportText);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task A_picker_that_fails_says_why_instead_of_crashing()
    {
        _saver.Fail = new InvalidOperationException("no window");

        await _activity.ExportCommand.ExecuteAsync(null);

        Assert.Equal("Diagnostics were not saved: no window", _activity.ExportText);
    }

    [Fact]
    public async Task Events_during_a_reload_after_a_reconnect_are_kept()
    {
        _client.Log(ServiceEventKinds.Paused, push: false);
        _client.Log(ServiceEventKinds.Resumed, push: false);
        await _activity.ActivateAsync();

        // Reinstalled service: the log starts again at 1, and seq 2 arrives live while the reload is in flight.
        _client.Activity.Clear();
        _client.Log(ServiceEventKinds.ProfilesChanged, push: false);
        _client.OnCall = name =>
        {
            if (name == "getActivity")
            {
                _client.OnCall = null;
                _client.Log(ServiceEventKinds.Applied, "cs2-zsets");
            }
        };
        _client.Connect();

        Assert.Equal(["Optimized cs2-zsets", "Games on Auto changed"], _activity.Changes.Select(c => c.Title));
    }

    [Fact]
    public async Task Events_during_a_load_do_not_start_more_loads()
    {
        await _activity.ActivateAsync();
        _client.Log(ServiceEventKinds.Paused, push: false);
        _client.OnCall = name =>
        {
            if (name == "getActivity")
            {
                _client.OnCall = null;
                _client.Log(ServiceEventKinds.Resumed);
                _client.Log(ServiceEventKinds.Paused);
            }
        };
        _client.Log(ServiceEventKinds.Resumed);

        Assert.Equal([0L, 0L], _client.ActivityCalls);
        Assert.Equal([4L, 3L, 2L, 1L], _activity.Changes.Select(c => c.Seq));
    }

    [Fact]
    public async Task A_failed_export_says_why()
    {
        _client.Fail = new IOException("pipe closed");

        await _activity.ExportCommand.ExecuteAsync(null);

        Assert.Equal("Diagnostics were not saved: pipe closed", _activity.ExportText);
        Assert.Null(_saver.Suggested);
    }

    [Fact]
    public async Task A_file_that_cannot_be_written_says_why()
    {
        _saver.Path = Path.Combine(_folder, "missing", "picked.zip");

        await _activity.ExportCommand.ExecuteAsync(null);

        Assert.StartsWith("Diagnostics were not saved: ", _activity.ExportText, StringComparison.Ordinal);
    }

    private sealed class FakeSaver : IFileSavePicker
    {
        public string? Path { get; set; }

        public string? Suggested { get; private set; }

        public Exception? Fail { get; set; }

        public Task<string?> PickAsync(string suggestedName)
        {
            Suggested = suggestedName;
            return Fail is { } ex ? Task.FromException<string?>(ex) : Task.FromResult(Path);
        }
    }
}
