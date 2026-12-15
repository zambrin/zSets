using ZSets.App.ViewModels;
using ZSets.Client;
using ZSets.Core.Policies;
using ZSets.Core.Watching;

namespace ZSets.App.Tests;

public sealed class GameSettingsViewModelTests
{
    private readonly FakeClient _client = new();
    private readonly AppState _state;
    private readonly List<string> _opened = [];
    private int _closed;

    public GameSettingsViewModelTests()
    {
        _client.Profiles.Clear();
        _client.Profiles.Add(TestData.Summary("cs2-game-power", enabled: true));
        _client.Profiles.Add(TestData.Summary("mine", enabled: false, source: "saved"));
        _client.Stored["mine"] = new Profile
        {
            Name = "mine",
            Description = "Mine",
            Executables = ["cs2.exe"],
            Policy = PolicyKind.Inverse,
            GameCores = new GameCores { Smt = SmtUse.OneThreadPerCore, EfficiencyClusters = 1, SkipFirstCore = true },
            Chain = new ChainRules { Enabled = false, Launchers = ["mylauncher.exe"] },
            Power = new PowerRules { Mode = PowerMode.Coexist },
            NeverTouch = ["obs64.exe", "discord.exe"],
        };
        _client.Stored["cs2-game-power"] = new Profile
        {
            Name = "cs2-game-power",
            Executables = ["cs2.exe"],
            Policy = PolicyKind.Game,
            Power = new PowerRules { Mode = PowerMode.Session, Plan = "boost" },
        };
        _state = new AppState(_client, new InlineDispatcher());
        _state.Start();
        _client.Connect(TestData.Status(profiles: ["cs2-game-power"]));
    }

    private GameSettingsViewModel Open(string name)
    {
        var vm = new GameSettingsViewModel(_state, name, "Counter-Strike 2", GameArt.None, _opened.Add, () => _closed++);
        vm.LoadAsync().GetAwaiter().GetResult();
        return vm;
    }

    [Fact]
    public void A_saved_profile_maps_to_plain_settings()
    {
        var vm = Open("mine");

        Assert.True(vm.IsLoaded);
        Assert.True(vm.CanEdit);
        Assert.Equal(1, vm.ModeIndex);
        Assert.False(vm.HyperThreading);
        Assert.Equal(1, vm.EfficiencyGroups);
        Assert.False(vm.IncludeLauncher);
        Assert.False(vm.BoostWhilePlaying);
        Assert.Equal("obs64.exe\ndiscord.exe", vm.AppsToLeaveAlone);
        Assert.False(vm.IsAuto);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void A_shipped_profile_is_read_only()
    {
        var vm = Open("cs2-game-power");

        Assert.True(vm.IsLoaded);
        Assert.True(vm.IsShipped);
        Assert.False(vm.CanEdit);
        Assert.True(vm.BoostWhilePlaying);
        Assert.True(vm.IsAuto);
    }

    [Fact]
    public void The_i7_14700K_has_three_efficiency_groups_to_offer()
    {
        var vm = Open("mine");

        Assert.Equal(3, vm.MaxEfficiencyGroups);

        vm.EfficiencyGroups = 7;

        Assert.Equal(3, vm.EfficiencyGroups);
    }

    [Fact]
    public void Edits_map_back_to_the_profile_and_keep_everything_else()
    {
        var vm = Open("mine");

        vm.ModeIndex = 2;
        vm.HyperThreading = true;
        vm.EfficiencyGroups = 2;
        vm.IncludeLauncher = true;
        vm.BoostWhilePlaying = true;
        vm.AppsToLeaveAlone = " obs64.exe , vlc.exe\r\n\r\nOBS64.EXE\n";

        Assert.True(vm.IsDirty);
        var p = vm.Edited();
        Assert.Equal(PolicyKind.InverseAndGame, p.Policy);
        Assert.Equal(SmtUse.AllThreads, p.GameCores.Smt);
        Assert.Equal(2, p.GameCores.EfficiencyClusters);
        Assert.True(p.GameCores.SkipFirstCore);
        Assert.True(p.Chain.Enabled);
        Assert.Equal(["mylauncher.exe"], p.Chain.Launchers);
        Assert.Equal(PowerMode.Session, p.Power.Mode);
        Assert.Equal("boost", p.Power.Plan);
        Assert.Equal(["obs64.exe", "vlc.exe"], p.NeverTouch);
        Assert.Equal("Mine", p.Description);
    }

    [Fact]
    public void Boost_off_lets_windows_keep_its_plan()
    {
        var vm = Open("cs2-game-power");
        var copy = vm.Edited() with { Name = "x" };
        _client.Stored["x"] = copy;
        _client.Profiles.Add(TestData.Summary("x", enabled: false, source: "saved"));
        _client.Raise(ServiceEventKinds.ProfileSaved, TestData.Status(profiles: ["cs2-game-power"]));
        var x = Open("x");

        x.BoostWhilePlaying = false;

        Assert.Equal(PowerMode.Coexist, x.Edited().Power.Mode);
        Assert.Null(x.Edited().Power.Plan);
    }

    [Fact]
    public void Boost_back_on_keeps_a_plan_picked_in_the_file()
    {
        _client.Stored["mine"] = _client.Stored["mine"] with { Power = new PowerRules { Mode = PowerMode.Session, Plan = "custom" } };
        var vm = Open("mine");

        vm.BoostWhilePlaying = false;
        vm.BoostWhilePlaying = true;

        Assert.Equal("custom", vm.Edited().Power.Plan);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public async Task Save_previews_then_saves_and_is_clean_again()
    {
        var vm = Open("mine");
        vm.HyperThreading = true;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(SmtUse.AllThreads, _client.Planned.Single().GameCores.Smt);
        Assert.Equal(SmtUse.AllThreads, _client.Saved.Single().GameCores.Smt);
        Assert.Equal(["getProfile", "planProfile", "saveProfile"], _client.Calls.Where(c => c is not ("getTopology" or "listProfiles")));
        Assert.False(vm.IsDirty);
        Assert.NotNull(vm.Notice);
        Assert.Null(vm.ErrorText);
    }

    [Fact]
    public async Task A_refused_save_keeps_the_edits_and_shows_why()
    {
        var vm = Open("mine");
        vm.HyperThreading = true;
        _client.Fail = new ServiceRpcException("power setting not allowed");

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsDirty);
        Assert.Equal("power setting not allowed", vm.ErrorText);
    }

    [Fact]
    public async Task Preview_shows_the_plan()
    {
        var vm = Open("mine");

        await vm.PreviewCommand.ExecuteAsync(null);

        Assert.Equal("plan", vm.PreviewText);
    }

    [Fact]
    public void Reset_drops_the_edits()
    {
        var vm = Open("mine");
        vm.ModeIndex = 0;
        vm.AppsToLeaveAlone = "";

        vm.ResetCommand.Execute(null);

        Assert.Equal(1, vm.ModeIndex);
        Assert.Equal("obs64.exe\ndiscord.exe", vm.AppsToLeaveAlone);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public async Task Duplicate_saves_an_editable_copy_and_opens_it()
    {
        var vm = Open("cs2-game-power");

        await vm.DuplicateCommand.ExecuteAsync(null);

        Assert.Equal("cs2-game-power-copy", _client.Saved.Single().Name);
        Assert.Equal(["cs2-game-power-copy"], _opened);
    }

    [Fact]
    public async Task Delete_turns_auto_off_first_then_closes()
    {
        _client.Raise(ServiceEventKinds.ProfilesChanged, TestData.Status(profiles: ["mine", "cs2-game-power"]));
        var vm = Open("mine");

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(["cs2-game-power"], _client.SetProfilesCalls.Single());
        Assert.Equal(["mine"], _client.Deleted);
        Assert.Equal(1, _closed);
    }

    [Fact]
    public void Shipped_profiles_cannot_be_saved_or_deleted()
    {
        var vm = Open("cs2-game-power");

        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.False(vm.DeleteCommand.CanExecute(null));
        Assert.True(vm.DuplicateCommand.CanExecute(null));
    }

    [Fact]
    public async Task Auto_follows_the_service_and_can_be_switched()
    {
        var vm = Open("mine");

        await vm.SetAutoAsync(true);

        Assert.Equal(["mine", "cs2-game-power"], _client.SetProfilesCalls.Single());
        Assert.True(vm.IsAuto);
    }

    [Fact]
    public void The_profile_file_is_shown_as_json()
    {
        var vm = Open("mine");

        Assert.Contains("\"name\": \"mine\"", vm.ProfileText, StringComparison.Ordinal);
    }

    [Fact]
    public void A_profile_that_does_not_load_says_so()
    {
        _client.Fail = new ServiceRpcException("no such profile");

        var vm = Open("mine");

        Assert.False(vm.IsLoaded);
        Assert.Equal("no such profile", vm.ErrorText);
    }

    [Fact]
    public async Task A_failed_remove_turns_auto_back_on()
    {
        _client.Raise(ServiceEventKinds.ProfilesChanged, TestData.Status(profiles: ["mine", "cs2-game-power"]));
        var vm = Open("mine");
        _client.OnCall = c => _client.Fail = c == "setProfiles" ? null : new ServiceRpcException("file is locked");

        await vm.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(["mine", "cs2-game-power"], _client.SetProfilesCalls[^1]);
        Assert.Equal("file is locked", vm.ErrorText);
        Assert.Equal(0, _closed);
    }

    [Fact]
    public async Task An_unexpected_failure_while_removing_does_not_hang()
    {
        _client.Raise(ServiceEventKinds.ProfilesChanged, TestData.Status(profiles: ["mine"]));
        var vm = Open("mine");
        _client.Fail = new InvalidOperationException("bad reply");

        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.DeleteCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_messy_list_of_apps_does_not_count_as_an_edit()
    {
        _client.Stored["mine"] = _client.Stored["mine"] with { NeverTouch = ["obs64.exe", " OBS64.exe", ""] };

        var vm = Open("mine");

        Assert.False(vm.IsDirty);
        Assert.Equal("obs64.exe", vm.AppsToLeaveAlone);
    }
}

