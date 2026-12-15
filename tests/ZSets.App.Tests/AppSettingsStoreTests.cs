using ZSets.App.ViewModels;

namespace ZSets.App.Tests;

public sealed class AppSettingsStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "zsets-set-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    [Fact]
    public void A_missing_file_gives_defaults()
    {
        Assert.Equal(AppTheme.System, new AppSettingsStore(_folder).Load().Theme);
    }

    [Fact]
    public void Saved_settings_read_back()
    {
        var store = new AppSettingsStore(_folder);

        store.Save(new AppSettings { Theme = AppTheme.Light });

        Assert.Equal(AppTheme.Light, new AppSettingsStore(_folder).Load().Theme);
    }

    [Fact]
    public void A_broken_file_gives_defaults()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, AppSettingsStore.FileName), "{ not json");

        Assert.Equal(AppTheme.System, new AppSettingsStore(_folder).Load().Theme);
    }

    [Fact]
    public void New_settings_default_to_notifications_and_badge_on()
    {
        var settings = new AppSettingsStore(_folder).Load();

        Assert.True(settings.Notifications);
        Assert.True(settings.TaskbarBadge);
        Assert.False(settings.StartupAsked);
        Assert.False(settings.TrayHintShown);
        Assert.Empty(settings.RecentGames);
    }

    [Fact]
    public void Updates_build_on_the_current_settings_and_are_saved()
    {
        var store = new AppSettingsStore(_folder);
        var changes = 0;
        store.Changed += (_, _) => changes++;

        store.Update(s => s with { Theme = AppTheme.Dark });
        store.Update(s => s with { RecentGames = ["cs2-zsets"] });

        Assert.Equal(AppTheme.Dark, store.Current.Theme);
        Assert.Equal(2, changes);
        var read = new AppSettingsStore(_folder).Current;
        Assert.Equal(AppTheme.Dark, read.Theme);
        Assert.Equal(["cs2-zsets"], read.RecentGames);
    }

    [Fact]
    public void An_update_that_changes_nothing_is_not_saved_or_raised()
    {
        var store = new AppSettingsStore(_folder);
        var changes = 0;
        store.Changed += (_, _) => changes++;

        store.Update(s => s with { RecentGames = [] });

        Assert.Equal(0, changes);
        Assert.False(File.Exists(Path.Combine(_folder, AppSettingsStore.FileName)));
    }

    [Fact]
    public void An_update_that_cannot_be_saved_still_holds_in_memory()
    {
        File.WriteAllText(_folder, "");
        try
        {
            var store = new AppSettingsStore(_folder);

            Assert.False(store.Update(s => s with { Notifications = false }));

            Assert.False(store.Current.Notifications);
        }
        finally
        {
            File.Delete(_folder);
        }
    }
}
