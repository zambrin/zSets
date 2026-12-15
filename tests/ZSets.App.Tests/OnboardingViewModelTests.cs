using ZSets.App.ViewModels;
using ZSets.Client;

namespace ZSets.App.Tests;

public sealed class OnboardingViewModelTests
{
    private readonly FakeClient _client = new();
    private readonly FakeInstaller _installer = new();
    private readonly OnboardingViewModel _onboarding;

    public OnboardingViewModelTests()
    {
        var state = new AppState(_client, new InlineDispatcher());
        _onboarding = new OnboardingViewModel(state, _installer);
        state.Start();
    }

    [Fact]
    public async Task Install_runs_the_installer_with_the_default_profile()
    {
        await _onboarding.InstallCommand.ExecuteAsync(null);

        Assert.Equal(["cs2-game-power"], Assert.Single(_installer.Runs));
        Assert.True(_onboarding.Installed);
        Assert.Equal("Installed. Connecting to the service…", _onboarding.Message);
    }

    [Theory]
    [InlineData(ServiceInstallOutcome.Cancelled, null, "Installation was cancelled. zSets needs its service to change anything.")]
    [InlineData(ServiceInstallOutcome.Failed, "exit code 1", "Installation failed: exit code 1")]
    [InlineData(ServiceInstallOutcome.NotFound, null, "zsets.exe was not found next to the app. Reinstall zSets.")]
    public async Task Each_outcome_has_plain_words(ServiceInstallOutcome outcome, string? message, string expected)
    {
        _installer.Outcome = outcome;
        _installer.Message = message;

        await _onboarding.InstallCommand.ExecuteAsync(null);

        Assert.Equal(expected, _onboarding.Message);
        Assert.False(_onboarding.Installed);
    }

    [Fact]
    public void Connecting_closes_the_onboarding()
    {
        var closed = false;
        _onboarding.CloseRequested += (_, _) => closed = true;

        _client.Connect();

        Assert.True(closed);
    }

    [Fact]
    public void The_text_says_what_the_service_never_does()
    {
        Assert.Contains("never", _onboarding.NeverDoes, StringComparison.Ordinal);
        Assert.Equal(ConnectionState.Stopped, _client.State);
    }
}
