using ZSets.Core.Display;

namespace ZSets.Core.Tests.Display;

public sealed class MpoSwitchTests
{
    private readonly FakeMpoRegistry _registry = new();
    private readonly MemoryMpoBackupStore _backups = new();

    private MpoSwitch Switch() => new(_registry, _backups, TimeProvider.System);

    [Fact]
    public void Off_writes_both_disable_values()
    {
        var report = Switch().Set(MpoMode.Off);

        Assert.True(report.AllOk);
        Assert.Equal(1u, _registry.Values[MpoValue.DisableOverlays]);
        Assert.Equal(5u, _registry.Values[MpoValue.OverlayTestMode]);
        Assert.False(_registry.Values.ContainsKey(MpoValue.OverlayMinFps));
        Assert.Equal(MpoState.Off, MpoSettings.Classify(Switch().ReadAll().Value!));
    }

    [Fact]
    public void Backup_is_taken_once_before_the_first_change()
    {
        _registry.Values[MpoValue.OverlayMinFps] = 3;

        var first = Switch().Set(MpoMode.Off);
        var second = Switch().Set(MpoMode.LowFps);

        Assert.True(first.BackupTaken);
        Assert.False(second.BackupTaken);
        Assert.Equal(3u, _backups.Current!.Values[MpoValue.OverlayMinFps]);
        Assert.Null(_backups.Current.Values[MpoValue.DisableOverlays]);
    }

    [Fact]
    public void Undo_puts_back_the_values_from_before_and_forgets_the_backup()
    {
        _registry.Values[MpoValue.OverlayMinFps] = 3;
        Switch().Set(MpoMode.Off);

        var report = Switch().Undo();

        Assert.NotNull(report);
        Assert.True(report.AllOk);
        Assert.Equal(new Dictionary<MpoValue, uint> { [MpoValue.OverlayMinFps] = 3 }, _registry.Values);
        Assert.Null(_backups.Current);
    }

    [Fact]
    public void Undo_without_a_backup_does_nothing()
    {
        Assert.Null(Switch().Undo());
        Assert.Empty(_registry.Calls);
    }

    [Fact]
    public void Setting_the_current_mode_writes_nothing_and_takes_no_backup()
    {
        var report = Switch().Set(MpoMode.Default);

        Assert.Empty(report.Changes);
        Assert.False(report.BackupTaken);
        Assert.Null(_backups.Current);
        Assert.Empty(_registry.Calls);
    }

    [Fact]
    public void Denied_writes_are_reported_and_the_backup_is_kept()
    {
        _registry.DenyWrites = true;

        var report = Switch().Set(MpoMode.Off);

        Assert.False(report.AllOk);
        Assert.All(report.Changes, c => Assert.Equal(ZSets.Core.Applying.ControlStatus.AccessDenied, c.Result.Status));
        Assert.NotNull(_backups.Current);
    }

    [Theory]
    [InlineData(null, null, null, MpoState.Default)]
    [InlineData(null, null, 0u, MpoState.LowFps)]
    [InlineData(1u, 5u, null, MpoState.Off)]
    [InlineData(null, 5u, null, MpoState.Custom)]
    [InlineData(1u, null, null, MpoState.Custom)]
    public void Classify_names_the_state(uint? disable, uint? testMode, uint? minFps, MpoState expected)
    {
        var values = new Dictionary<MpoValue, uint?>
        {
            [MpoValue.DisableOverlays] = disable,
            [MpoValue.OverlayTestMode] = testMode,
            [MpoValue.OverlayMinFps] = minFps,
        };

        Assert.Equal(expected, MpoSettings.Classify(values));
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(1u, null, true)]
    [InlineData(0u, null, false)]
    [InlineData(null, 5u, true)]
    [InlineData(null, 4u, false)]
    public void Either_disable_value_asks_mpo_off(uint? disable, uint? testMode, bool expected)
    {
        var values = new Dictionary<MpoValue, uint?> { [MpoValue.DisableOverlays] = disable, [MpoValue.OverlayTestMode] = testMode };

        Assert.Equal(expected, MpoSettings.AsksMpoOff(values));
    }

    [Fact]
    public void File_store_round_trips_absent_values()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zsets-mpo-{Guid.NewGuid():N}.json");
        try
        {
            var store = new FileMpoBackupStore(path);
            store.Save(new MpoBackup { Values = new() { [MpoValue.DisableOverlays] = null, [MpoValue.OverlayMinFps] = 0 } });

            var loaded = store.Load()!;

            Assert.Null(loaded.Values[MpoValue.DisableOverlays]);
            Assert.Equal(0u, loaded.Values[MpoValue.OverlayMinFps]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Restart_is_pending_while_planes_remain_after_asking_off()
    {
        var display = new DisplayPlanes { MonitorName = "M", GdiName = @"\\.\DISPLAY1", Queried = true, MaxPlanes = 3 };
        var off = MpoSettings.Target(MpoMode.Off);

        Assert.True(DisplayReport.RestartPending([display], off));
        Assert.False(DisplayReport.RestartPending([display with { MaxPlanes = 1 }], off));
        Assert.False(DisplayReport.RestartPending([display], MpoSettings.Target(MpoMode.Default)));
    }
}
