using ZSets.App.ViewModels;

namespace ZSets.App.Tests;

internal sealed class FakeStartupEntry : IStartupEntry
{
    public string? Value { get; set; }

    public bool Fail { get; set; }

    public int Writes { get; private set; }

    public string? Read() => Fail ? throw new UnauthorizedAccessException("no") : Value;

    public void Write(string value)
    {
        if (Fail)
        {
            throw new UnauthorizedAccessException("no");
        }

        Writes++;
        Value = value;
    }

    public void Delete()
    {
        if (Fail)
        {
            throw new UnauthorizedAccessException("no");
        }

        Value = null;
    }
}

public sealed class StartWithWindowsTests
{
    private const string App = @"C:\Program Files\zSets\ZSets.App.exe";
    private readonly FakeStartupEntry _entry = new();

    [Fact]
    public void The_command_starts_the_app_in_the_tray() =>
        Assert.Equal("\"C:\\Program Files\\zSets\\ZSets.App.exe\" --tray", StartWithWindows.CommandFor(App));

    [Fact]
    public void Turning_it_on_and_off_writes_and_removes_the_value()
    {
        var startup = new StartWithWindows(_entry, App);
        Assert.False(startup.IsOn);

        Assert.True(startup.Set(true));
        Assert.True(startup.IsOn);
        Assert.Equal(StartWithWindows.CommandFor(App), _entry.Value);

        Assert.True(startup.Set(false));
        Assert.False(startup.IsOn);
        Assert.Null(_entry.Value);
    }

    [Fact]
    public void A_value_for_an_old_place_is_moved_to_this_app()
    {
        _entry.Value = "\"D:\\old\\ZSets.App.exe\" --tray";
        var startup = new StartWithWindows(_entry, App);

        startup.Repair();

        Assert.Equal(StartWithWindows.CommandFor(App), _entry.Value);
        startup.Repair();
        Assert.Equal(1, _entry.Writes);
    }

    [Fact]
    public void Repair_leaves_it_off_when_off()
    {
        new StartWithWindows(_entry, App).Repair();

        Assert.Null(_entry.Value);
    }

    [Fact]
    public void A_locked_registry_reads_as_off_and_says_it_failed()
    {
        _entry.Fail = true;
        var startup = new StartWithWindows(_entry, App);

        Assert.False(startup.IsOn);
        Assert.False(startup.Set(true));
        startup.Repair();
    }
}
