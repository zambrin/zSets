using ZSets.App.ViewModels;
using ZSets.Client;

namespace ZSets.App.Tests;

public sealed class ShellViewModelTests
{
    private readonly FakeClient _client = new();
    private readonly ShellViewModel _shell;

    public ShellViewModelTests()
    {
        var state = new AppState(_client, new InlineDispatcher());
        _shell = new ShellViewModel(state);
        state.Start();
    }

    [Fact]
    public void Navigation_has_the_pages_of_the_design_with_settings_in_the_footer()
    {
        Assert.Equal(["home", "games", "apps", "powerPlans", "activity", "pcCheck"], _shell.Pages.Select(p => p.Key));
        Assert.Equal("settings", Assert.Single(_shell.FooterPages).Key);
        Assert.Equal("home", _shell.Selected.Key);
    }

    [Fact]
    public void Only_built_pages_are_ready()
    {
        Assert.Equal(["home", "games", "activity", "pcCheck", "settings"], _shell.Pages.Concat(_shell.FooterPages).Where(p => p.Ready).Select(p => p.Key));
    }

    [Fact]
    public void Navigate_selects_by_key_and_ignores_unknown_keys()
    {
        _shell.Navigate("settings");
        Assert.Equal("settings", _shell.Selected.Key);

        _shell.Navigate("nope");
        Assert.Equal("settings", _shell.Selected.Key);
    }

    [Fact]
    public void Onboarding_shows_when_the_service_is_missing_until_dismissed()
    {
        Assert.False(_shell.ShowOnboarding);

        _client.SetState(ConnectionState.Unreachable);
        Assert.True(_shell.ShowOnboarding);

        _shell.DismissOnboarding();
        Assert.False(_shell.ShowOnboarding);
    }
}
