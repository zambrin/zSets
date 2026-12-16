using ZSets.App.ViewModels;
using ZSets.Client;

namespace ZSets.App.Tests;

public sealed class SettingsViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "zsets-app-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClient _client = new();
    private readonly FakeInstaller _installer = new();
    private readonly FakeStartupEntry _startup = new();
    private readonly AppState _state;
    private readonly AppSettingsStore _store;
    private readonly SettingsViewModel _settings;

    public SettingsViewModelTests()
    {
        _state = new AppState(_client, new InlineDispatcher());
        _store = new AppSettingsStore(_folder);
        _settings = new SettingsViewModel(_state, _store, _installer, Startup(), "0.7.0");
        _state.Start();
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    [Fact]
    public void Service_and_processor_are_described_in_plain_words()
    {
        _client.Connect();

        Assert.Equal("Running", _settings.ServiceState);
        Assert.Equal("Version 1.2.3, protocol 2, detection etw", _settings.ServiceDetail);
        Assert.Equal("Intel(R) Core(TM) i7-14700K", _settings.ProcessorName);
        Assert.Equal("8 performance cores, 12 efficiency cores, 28 threads", _settings.ProcessorDetail);
        Assert.Equal("0.7.0", _settings.AppVersion);
    }

    [Fact]
    public void An_unreachable_service_says_so()
    {
        _client.SetState(ConnectionState.Unreachable);

        Assert.Equal("Not installed", _settings.ServiceState);
    }

    [Fact]
    public void The_theme_is_saved_and_read_back()
    {
        string? applied = null;
        _settings.ThemeChanged += (_, theme) => applied = theme.ToString();

        _settings.Theme = AppTheme.Dark;

        Assert.Equal("Dark", applied);
        Assert.Equal(AppTheme.Dark, new SettingsViewModel(_state, new AppSettingsStore(_folder), _installer, Startup(), "0.7.0").Theme);
        Assert.Equal(2, _settings.ThemeIndex);
    }

    [Fact]
    public async Task Repair_reinstalls_the_service_keeping_its_profiles()
    {
        await _settings.RepairCommand.ExecuteAsync(null);

        Assert.Empty(Assert.Single(_installer.Runs));
        Assert.Equal("The service was repaired.", _settings.RepairText);
    }

    [Fact]
    public async Task A_cancelled_repair_says_so()
    {
        _installer.Outcome = ServiceInstallOutcome.Cancelled;

        await _settings.RepairCommand.ExecuteAsync(null);

        Assert.Equal("Repair was cancelled.", _settings.RepairText);
    }

    [Fact]
    public void A_theme_that_cannot_be_saved_still_applies()
    {
        // A file where the folder should be makes every save fail.
        File.WriteAllText(_folder, "");
        try
        {
            var settings = new SettingsViewModel(_state, new AppSettingsStore(_folder), _installer, Startup(), "0.7.0");

            settings.Theme = AppTheme.Light;

            Assert.Equal(AppTheme.Light, settings.Theme);
        }
        finally
        {
            File.Delete(_folder);
        }
    }

    private StartWithWindows Startup() => new(_startup, @"C:\zSets\ZSets.App.exe");

    [Fact]
    public void Start_with_Windows_writes_the_run_value()
    {
        Assert.False(_settings.StartWithWindows);

        _settings.StartWithWindows = true;

        Assert.True(_settings.StartWithWindows);
        Assert.Equal("\"C:\\zSets\\ZSets.App.exe\" --tray", _startup.Value);
        _settings.StartWithWindows = false;
        Assert.Null(_startup.Value);
    }

    [Fact]
    public void Start_with_Windows_that_fails_says_so_and_stays_off()
    {
        _startup.Fail = true;

        _settings.StartWithWindows = true;

        Assert.False(_settings.StartWithWindows);
        Assert.Equal("Windows did not let zSets change its start-up setting.", _settings.StartupError);
    }

    [Fact]
    public void Notifications_and_badge_switches_are_saved()
    {
        Assert.True(_settings.Notifications);
        Assert.True(_settings.TaskbarBadge);

        _settings.Notifications = false;
        _settings.TaskbarBadge = false;

        Assert.False(_store.Current.Notifications);
        Assert.False(_store.Current.TaskbarBadge);
        Assert.False(new AppSettingsStore(_folder).Current.Notifications);
    }

    [Fact]
    public void Notifications_say_why_they_cannot_show_when_zSets_runs_as_administrator()
    {
        Assert.Null(_settings.NotificationsNote);

        var elevated = new SettingsViewModel(_state, _store, _installer, Startup(), "0.7.0", runningElevated: true);

        Assert.Equal("Windows does not show notifications from apps run as administrator. Choose Exit in the zSets tray menu, then open zSets again from Start or Explorer.", elevated.NotificationsNote);
    }

    [Fact]
    public void Start_up_is_asked_once_on_the_first_run()
    {
        Assert.True(_settings.ShouldAskStartup);

        _settings.AnswerStartup(true);

        Assert.False(_settings.ShouldAskStartup);
        Assert.True(_settings.StartWithWindows);
        Assert.False(new SettingsViewModel(_state, new AppSettingsStore(_folder), _installer, Startup(), "0.7.0").ShouldAskStartup);
    }

    [Fact]
    public void A_yes_that_Windows_refused_is_asked_again()
    {
        _startup.Fail = true;

        _settings.AnswerStartup(true);

        Assert.True(_settings.ShouldAskStartup);
        Assert.False(_settings.StartWithWindows);
    }

    [Fact]
    public void Saying_no_to_start_up_leaves_it_off_and_is_not_asked_again()
    {
        _settings.AnswerStartup(false);

        Assert.False(_settings.ShouldAskStartup);
        Assert.False(_settings.StartWithWindows);
        Assert.Null(_startup.Value);
    }

    [Fact]
    public void A_start_up_value_that_exists_already_counts_as_asked()
    {
        _startup.Value = "\"D:\\old\\ZSets.App.exe\" --tray";

        var settings = new SettingsViewModel(_state, new AppSettingsStore(_folder), _installer, Startup(), "0.7.0");

        Assert.False(settings.ShouldAskStartup);
        Assert.True(settings.StartWithWindows);
    }
}
