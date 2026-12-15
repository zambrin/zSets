using ZSets.App.ViewModels;
using ZSets.Client;
using ZSets.Core.Policies;
using ZSets.Core.Watching;

namespace ZSets.App.Tests;

public sealed class GamesViewModelTests
{
    private readonly FakeClient _client = new();
    private readonly FakeLibrary _library = new();
    private readonly AppState _state;
    private readonly GamesViewModel _games;

    public GamesViewModelTests()
    {
        _client.Profiles.Clear();
        _client.Profiles.Add(TestData.Summary("cs2-game-power", enabled: true));
        _client.Profiles.Add(TestData.Summary("cs2-inverse", enabled: false));
        _client.Profiles.Add(TestData.Summary("r5apex-zsets", enabled: false, source: "saved", exe: "r5apex.exe", description: "Apex Legends (made in the zSets app)"));
        _client.Stored[GameProfiles.Template] = new Profile
        {
            Name = GameProfiles.Template,
            Description = "CS2 words",
            Executables = ["cs2.exe"],
            Policy = PolicyKind.Game,
            Power = new PowerRules { Mode = PowerMode.Session, Plan = "boost" },
        };
        _library.ByExe["cs2.exe"] = new GameInfo("730", "Counter-Strike 2", new GameArt("cover.jpg", "hero.jpg", null, "logo.png", null));
        _state = new AppState(_client, new InlineDispatcher());
        _games = new GamesViewModel(_state, _library, Inline);
        _state.Start();
        _client.Connect(TestData.Status(profiles: ["cs2-game-power"]));
    }

    private static Task Inline(Action work)
    {
        work();
        return Task.CompletedTask;
    }

    [Fact]
    public void Saved_profiles_come_first_then_shipped_ones()
    {
        Assert.Equal(["r5apex-zsets", "cs2-game-power", "cs2-inverse"], _games.Games.Select(g => g.Name));
        Assert.False(_games.IsEmpty);
    }

    [Fact]
    public void Cards_have_the_game_name_art_and_auto_state()
    {
        var cs2 = _games.Games.Single(g => g.Name == "cs2-game-power");
        var apex = _games.Games.Single(g => g.Name == "r5apex-zsets");

        Assert.Equal("Counter-Strike 2", cs2.Title);
        Assert.Equal("cover.jpg", cs2.Art.Cover);
        Assert.True(cs2.IsAuto);
        Assert.False(cs2.IsSaved);
        Assert.Equal("Apex Legends", apex.Title);
        Assert.Equal(GameArt.None, apex.Art);
        Assert.False(apex.IsAuto);
        Assert.True(apex.IsSaved);
    }

    [Fact]
    public void Art_is_looked_up_once_per_game()
    {
        var finds = _library.Finds;

        _client.Raise(ServiceEventKinds.ProfilesChanged, TestData.Status(profiles: []));

        Assert.Equal(finds, _library.Finds);
        Assert.False(_games.Games.Single(g => g.Name == "cs2-game-power").IsAuto);
    }

    [Fact]
    public async Task Turning_auto_on_puts_the_game_first()
    {
        await _games.SetAutoAsync("r5apex-zsets", true);

        Assert.Equal(["r5apex-zsets", "cs2-game-power"], _client.SetProfilesCalls.Single());
        Assert.True(_games.Games.Single(g => g.Name == "r5apex-zsets").IsAuto);
    }

    [Fact]
    public async Task Turning_auto_off_removes_only_that_game()
    {
        await _games.SetAutoAsync("cs2-game-power", false);

        Assert.Empty(_client.SetProfilesCalls.Single());
    }

    [Fact]
    public async Task Auto_that_is_already_right_sends_nothing()
    {
        await _games.SetAutoAsync("cs2-game-power", true);

        Assert.Empty(_client.SetProfilesCalls);
    }

    [Fact]
    public async Task A_failed_call_shows_the_service_words()
    {
        _client.Fail = new ServiceRpcException("unknown profile");

        await _games.SetAutoAsync("r5apex-zsets", true);

        Assert.Equal("unknown profile", _games.ErrorText);
    }

    [Fact]
    public void The_featured_game_is_the_one_playing()
    {
        Assert.Equal("cs2-game-power", _games.Featured?.Name);

        _client.Raise(ServiceEventKinds.Applied, TestData.Status(WatchState.Active, active: "cs2-inverse", profiles: ["cs2-inverse"]));

        Assert.Equal("cs2-inverse", _games.Featured?.Name);
        Assert.True(_games.Featured!.IsPlaying);
    }

    [Fact]
    public void Without_hero_art_there_is_no_featured_game()
    {
        _client.Raise(ServiceEventKinds.ProfilesChanged, TestData.Status(profiles: ["r5apex-zsets"]));

        Assert.Null(_games.Featured);
    }

    [Fact]
    public async Task Adding_an_exe_saves_a_profile_from_the_template_turns_auto_on_and_opens_it()
    {
        _library.ByExe["eldenring.exe"] = new GameInfo("1245620", "ELDEN RING", GameArt.None);

        var name = (await _games.AddExecutableAsync(@"D:\Games\ELDEN RING\Game\eldenring.exe"));

        Assert.Equal("eldenring-zsets", name);
        var saved = _client.Saved.Single();
        Assert.Equal(["eldenring.exe"], saved.Executables);
        Assert.Equal("ELDEN RING (made in the zSets app)", saved.Description);
        Assert.Equal("boost", saved.Power.Plan);
        Assert.Equal(["eldenring-zsets", "cs2-game-power"], _client.SetProfilesCalls.Single());
        Assert.Contains(_games.Games, g => g.Name == "eldenring-zsets" && g.IsSaved);
        Assert.Equal("eldenring-zsets", _games.Settings?.Name);
    }

    [Fact]
    public async Task Adding_an_exe_that_has_a_saved_profile_opens_that_one()
    {
        var name = await _games.AddExecutableAsync(@"C:\Apex\R5Apex.exe");

        Assert.Equal("r5apex-zsets", name);
        Assert.Empty(_client.Saved);
        Assert.Equal("r5apex-zsets", _games.Settings?.Name);
    }

    [Fact]
    public async Task Adding_a_game_that_is_not_an_exe_is_refused()
    {
        Assert.Null(await _games.AddExecutableAsync(@"C:\Games\readme.txt"));
        Assert.Empty(_client.Saved);
        Assert.NotNull(_games.ErrorText);
    }

    [Fact]
    public async Task A_failed_save_opens_nothing()
    {
        _client.Fail = new ServiceRpcException("not allowed");

        Assert.Null(await _games.AddExecutableAsync(@"D:\x\game.exe"));
        Assert.Equal("not allowed", _games.ErrorText);
        Assert.Null(_games.Settings);
    }

    [Fact]
    public void Steam_games_list_for_the_add_dialog()
    {
        var game = new SteamGame("1172470", "Apex Legends", @"C:\Steam\steamapps\common\Apex Legends");
        _library.Games.Add(game);
        _library.Exes["1172470"] = [@"C:\Steam\steamapps\common\Apex Legends\r5apex.exe"];

        Assert.Equal([game], _games.SteamGames());
        Assert.Equal([@"C:\Steam\steamapps\common\Apex Legends\r5apex.exe"], _games.ExecutablesOf(game));
    }

    [Fact]
    public void Open_and_back()
    {
        _games.Open("cs2-game-power");

        Assert.Equal("cs2-game-power", _games.Settings?.Name);
        Assert.Equal("Counter-Strike 2", _games.Settings?.Title);

        _games.Back();

        Assert.Null(_games.Settings);
    }

    [Fact]
    public void Opening_an_unknown_profile_does_nothing()
    {
        _games.Open("nope");

        Assert.Null(_games.Settings);
    }

    [Fact]
    public async Task An_exe_covered_by_a_wildcard_opens_that_profile()
    {
        _client.Profiles.Add(TestData.Summary("mygame", enabled: false, source: "saved", exe: "MyGame*"));
        _client.Raise(ServiceEventKinds.ProfileSaved, TestData.Status(profiles: ["cs2-game-power"]));

        Assert.Equal("mygame", await _games.AddExecutableAsync(@"D:\MyGame\MyGame-Win64-Shipping.exe"));
        Assert.Empty(_client.Saved);
    }

    [Fact]
    public void The_steam_list_is_read_again_for_the_dialog()
    {
        _games.SteamGames();

        Assert.Equal(1, _library.Refreshes);
    }

    [Fact]
    public void A_game_asked_for_before_the_list_loads_opens_once_it_does()
    {
        var state = new AppState(_client, new InlineDispatcher());
        var games = new GamesViewModel(state, _library, Inline);

        games.OpenWhenLoaded("r5apex-zsets");
        Assert.Null(games.Settings);
        state.Start();
        _client.Connect(TestData.Status(profiles: ["cs2-game-power"]));

        Assert.Equal("r5apex-zsets", games.Settings?.Name);
    }

    [Fact]
    public void A_game_that_is_there_opens_at_once()
    {
        _games.OpenWhenLoaded("cs2-game-power");

        Assert.Equal("cs2-game-power", _games.Settings?.Name);
    }
}
