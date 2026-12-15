using ZSets.App.ViewModels;
using ZSets.Client;
using ZSets.Core.Watching;

namespace ZSets.App.Tests;

internal sealed class FakeTaskbar : INotifier, ITaskbarBadge, IJumpList
{
    public List<AppNotice> Notices { get; } = [];

    public List<bool> Badges { get; } = [];

    public List<JumpListContent> JumpLists { get; } = [];

    public void Show(AppNotice notice) => Notices.Add(notice);

    public void SetPlaying(bool playing) => Badges.Add(playing);

    public IReadOnlyList<AppCommand> Removed { get; set; } = [];

    public IReadOnlyList<AppCommand> Update(JumpListContent content)
    {
        JumpLists.Add(content);
        var removed = Removed;
        Removed = [];
        return removed;
    }
}

public sealed class TaskbarViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "zsets-tb-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClient _client = new();
    private readonly FakeTaskbar _taskbar = new();
    private readonly AppState _state;
    private readonly AppSettingsStore _store;
    private readonly TaskbarViewModel _vm;

    public TaskbarViewModelTests()
    {
        _client.Profiles.Add(TestData.Summary("cs2-zsets", source: "saved", description: "Counter-Strike 2 (made in the zSets app)"));
        _state = new AppState(_client, new InlineDispatcher());
        _store = new AppSettingsStore(_folder);
        _vm = new TaskbarViewModel(_state, new HomeViewModel(_state), _store, _taskbar, _taskbar, _taskbar);
        _state.Start();
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private void Play(string profile = "cs2-zsets") =>
        _client.Raise(ServiceEventKinds.Applied, TestData.Status(WatchState.Active, profile, [profile]), profile);

    private void Stop(string profile = "cs2-zsets") =>
        _client.Raise(ServiceEventKinds.Restored, TestData.Status(WatchState.Idle, null, [profile]), profile);

    [Fact]
    public void A_game_that_starts_gets_one_notification_with_a_pause_action()
    {
        _client.Connect();

        Play();
        Play(); // new processes joined the same session

        var notice = Assert.Single(_taskbar.Notices);
        Assert.Equal("Counter-Strike 2 is optimized", notice.Title);
        Assert.Equal("Pause", notice.ActionLabel);
        Assert.Equal(AppCommand.Pause, notice.Action);
    }

    [Fact]
    public void A_session_that_ends_says_its_changes_were_undone()
    {
        _client.Connect();
        Play();

        Stop();

        var notice = _taskbar.Notices[^1];
        Assert.Equal("Changes undone for Counter-Strike 2", notice.Title);
        Assert.Equal("Everything zSets changed for it is back as it was.", notice.Body);
        Assert.Equal(AppCommand.OpenPage("activity"), notice.Action);
    }

    [Fact]
    public void An_end_names_the_game_of_the_session_not_the_reason_text()
    {
        _client.Connect();
        Play();

        // A disabled profile ends with "profile cs2-zsets was disabled" where the name usually is.
        _client.Raise(ServiceEventKinds.Restored, TestData.Status(WatchState.Idle, null, []), "profile cs2-zsets was disabled");

        Assert.Equal("Changes undone for Counter-Strike 2", _taskbar.Notices[^1].Title);
    }

    [Fact]
    public void A_game_already_running_when_the_app_starts_is_not_announced()
    {
        _client.Connect(TestData.Status(WatchState.Active, "cs2-zsets", ["cs2-zsets"]));

        Play();

        Assert.Empty(_taskbar.Notices);
        Assert.True(_taskbar.Badges[^1]);
    }

    [Fact]
    public void Problems_are_shown_even_with_notifications_off()
    {
        _client.Connect();
        _store.Update(s => s with { Notifications = false });

        Play();
        Stop();
        _client.Push(new ServiceEvent(9, ServiceEventKinds.Problem, DateTimeOffset.UnixEpoch, null, "Could not apply cs2-zsets: access denied"));

        var notice = Assert.Single(_taskbar.Notices);
        Assert.Equal("zSets needs a look", notice.Title);
        Assert.Equal("Could not apply cs2-zsets: access denied", notice.Body);
        Assert.Equal(AppCommand.OpenPage("activity"), notice.Action);
    }

    [Fact]
    public void Replayed_connected_events_never_notify()
    {
        _client.Connect();
        _client.Raise("connected", TestData.Status(WatchState.Active, "cs2-zsets", ["cs2-zsets"]));

        Assert.Empty(_taskbar.Notices);
    }

    [Fact]
    public void The_badge_shows_while_a_game_is_optimized_and_only_changes_when_needed()
    {
        _client.Connect();
        Assert.Equal([false], _taskbar.Badges);

        Play();
        Play();
        Stop();

        Assert.Equal([false, true, false], _taskbar.Badges);
    }

    [Fact]
    public void Losing_the_service_clears_the_badge()
    {
        _client.Connect();
        Play();

        _client.SetState(ConnectionState.Unreachable);

        Assert.Equal([false, true, false], _taskbar.Badges);
    }

    [Fact]
    public void Games_the_user_removed_from_the_jump_list_are_forgotten()
    {
        _client.Connect();
        Play("a");
        Stop("a");
        Play("b");
        Stop("b");
        _taskbar.Removed = [AppCommand.OpenGame("a")];

        Play("c");

        Assert.Equal(["c", "b"], _store.Current.RecentGames);
        Assert.Equal(["c", "b"], _taskbar.JumpLists[^1].RecentGames.Select(g => g.Command.Argument));
    }

    [Fact]
    public void The_tray_hint_follows_the_notifications_switch()
    {
        _store.Update(s => s with { Notifications = false });

        _vm.WindowHidden();

        Assert.Empty(_taskbar.Notices);
    }

    [Fact]
    public void Turning_the_badge_off_clears_it()
    {
        _client.Connect();
        Play();

        _store.Update(s => s with { TaskbarBadge = false });
        Play();

        Assert.Equal([false, true, false], _taskbar.Badges);
    }

    [Fact]
    public void Recent_games_lead_the_jump_list_newest_first_and_are_kept()
    {
        _client.Connect();

        Play("cs2-game-power");
        Stop("cs2-game-power");
        Play();

        var jump = _taskbar.JumpLists[^1];
        Assert.Equal(["Counter-Strike 2", "cs2"], jump.RecentGames.Select(g => g.Title));
        Assert.Equal(AppCommand.OpenGame("cs2-zsets"), jump.RecentGames[0].Command);
        Assert.Equal(["cs2-zsets", "cs2-game-power"], _store.Current.RecentGames);
        Assert.Equal(["cs2-zsets", "cs2-game-power"], new AppSettingsStore(_folder).Current.RecentGames);
    }

    [Fact]
    public void Jump_list_titles_follow_the_profiles_once_they_load()
    {
        _client.Connect();
        Play("new-zsets");
        Assert.Equal("new-zsets", _taskbar.JumpLists[^1].RecentGames[0].Title);

        // A save answers with the new list before (or without) any event.
        _state.UseProfiles([.. _client.Profiles, TestData.Summary("new-zsets", source: "saved", exe: "new.exe", description: "New Game (made in the zSets app)")]);

        Assert.Equal("New Game", _taskbar.JumpLists[^1].RecentGames[0].Title);
    }

    [Fact]
    public void At_most_five_recent_games_are_kept()
    {
        _client.Connect();

        foreach (var n in Enumerable.Range(1, 7))
        {
            Play($"g{n}");
            Stop($"g{n}");
        }

        Assert.Equal(["g7", "g6", "g5", "g4", "g3"], _store.Current.RecentGames);
    }

    [Fact]
    public void Jump_list_tasks_follow_pause_and_are_not_rewritten_without_a_change()
    {
        _client.Connect();
        var count = _taskbar.JumpLists.Count;
        Assert.Equal(["Pause optimization", "Activity"], _taskbar.JumpLists[^1].Tasks.Select(t => t.Title));
        Assert.Equal(AppCommand.Pause, _taskbar.JumpLists[^1].Tasks[0].Command);

        _client.Raise(ServiceEventKinds.ProfilesChanged, TestData.Status());
        Assert.Equal(count, _taskbar.JumpLists.Count);

        _client.Raise(ServiceEventKinds.Paused, TestData.Status(WatchState.Paused));
        Assert.Equal(["Resume optimization", "Activity"], _taskbar.JumpLists[^1].Tasks.Select(t => t.Title));
        Assert.Equal(AppCommand.Resume, _taskbar.JumpLists[^1].Tasks[0].Command);
    }

    [Fact]
    public void The_tray_menu_follows_the_state()
    {
        _client.Connect();
        Assert.Equal("zSets: Ready", _vm.ToolTip);
        Assert.Equal(["Ready", "-", "Pause optimization", "-", "Open zSets", "Activity", "-", "Exit"], _vm.TrayItems.Select(i => i.Text));
        Assert.Null(_vm.TrayItems[0].Command);

        Play();
        Assert.Equal("zSets: Optimizing cs2-zsets", _vm.ToolTip);
        Assert.Equal(["Optimizing cs2-zsets", "-", "Pause optimization", "Undo changes now", "-", "Open zSets", "Activity", "-", "Exit"], _vm.TrayItems.Select(i => i.Text));

        _client.Raise(ServiceEventKinds.Paused, TestData.Status(WatchState.Paused));
        Assert.Equal("Resume optimization", _vm.TrayItems[2].Text);
    }

    [Fact]
    public void Without_the_service_the_menu_only_opens_and_exits()
    {
        _client.SetState(ConnectionState.Unreachable);

        Assert.Equal(["The zSets service is not installed", "-", "Open zSets", "Activity", "-", "Exit"], _vm.TrayItems.Select(i => i.Text));
    }

    [Fact]
    public async Task Pause_and_resume_run_through_the_service()
    {
        _client.Connect();

        await _vm.RunAsync(AppCommand.Pause);
        await _vm.RunAsync(AppCommand.Resume);
        await _vm.RunAsync(AppCommand.RestoreNow);

        Assert.Equal(["pause", "resume", "restoreNow"], _client.Calls.Where(c => c is "pause" or "resume" or "restoreNow"));
    }

    [Fact]
    public async Task Window_commands_are_passed_to_the_window()
    {
        var shown = new List<AppCommand>();
        var exits = 0;
        _vm.ShowRequested += (_, c) => shown.Add(c);
        _vm.ExitRequested += (_, _) => exits++;

        await _vm.RunAsync(AppCommand.Show);
        await _vm.RunAsync(AppCommand.OpenPage("activity"));
        await _vm.RunAsync(AppCommand.OpenGame("cs2-zsets"));
        await _vm.RunAsync(AppCommand.Exit);

        Assert.Equal([AppCommand.Show, AppCommand.OpenPage("activity"), AppCommand.OpenGame("cs2-zsets")], shown);
        Assert.Equal(1, exits);
    }

    [Fact]
    public void The_first_hide_to_the_tray_explains_where_zSets_went_once()
    {
        _vm.WindowHidden();
        _vm.WindowHidden();

        var notice = Assert.Single(_taskbar.Notices);
        Assert.Equal("zSets is still running", notice.Title);
        Assert.True(new AppSettingsStore(_folder).Current.TrayHintShown);
    }
}
