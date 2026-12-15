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
}
