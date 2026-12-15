using ZSets.Core.Display;
using ZSets.Core.SystemChecks;

namespace ZSets.Core.Tests.SystemChecks;

public sealed class SystemCheckTests
{
    private const RegistryRoot User = RegistryRoot.CurrentUser;
    private const RegistryRoot Machine = RegistryRoot.LocalMachine;
    private readonly FakeRegistry _registry = new();
    private readonly FakeGraphics _graphics = new();

    [Fact]
    public void Create_lists_every_check_of_the_design_once_in_page_order()
    {
        var checks = SystemCheckList.Create(new SystemReaders(_registry, _graphics, new FakeFirmware(), new FakePower("Balanced")));

        Assert.Equal(
            ["hags", "rebar", "driver", "refresh", "vrr", "mpo", "gameMode", "gameDvr", "memoryIntegrity", "windows", "memorySpeed", "powerPlan"],
            checks.Select(c => c.Id));
        Assert.Equal(
            [CheckGroup.Graphics, CheckGroup.Display, CheckGroup.Windows, CheckGroup.MemoryAndPower],
            checks.Select(c => c.Group).Distinct());
    }

    [Fact]
    public void A_reader_that_throws_gives_info_could_not_read_instead_of_failing()
    {
        _registry.Fail = new UnauthorizedAccessException("denied");

        var result = new GameModeCheck(_registry).Run();

        Assert.Equal(CheckStatus.Info, result.Status);
        Assert.Equal("Could not read", result.Value);
        Assert.Equal("gameMode", result.Id);
        Assert.Equal("Game Mode", result.Title);
    }

    [Fact]
    public void Game_mode_missing_value_means_on()
    {
        var result = new GameModeCheck(_registry).Run();

        Assert.Equal(CheckStatus.Good, result.Status);
        Assert.Equal("On", result.Value);
        Assert.Equal("ms-settings:gaming-gamemode", result.SettingsUri);
    }

    [Fact]
    public void Game_mode_off_is_worth_a_look()
    {
        _registry.Set(User, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 0);

        var result = new GameModeCheck(_registry).Run();

        Assert.Equal(CheckStatus.WorthALook, result.Status);
        Assert.Equal("Off", result.Value);
    }

    [Theory]
    [InlineData(true, true, CheckStatus.Good, "On")]
    [InlineData(true, false, CheckStatus.WorthALook, "Off")]
    [InlineData(false, false, CheckStatus.Info, "Not supported by your graphics card")]
    public void Gpu_scheduling_is_worth_a_look_only_when_supported_but_off(bool supported, bool enabled, CheckStatus status, string value)
    {
        _graphics.Scheduling = [new GpuScheduling("Microsoft Basic Render Driver", false, false), new GpuScheduling("NVIDIA GeForce RTX 4080", supported, enabled)];

        var result = new HardwareSchedulingCheck(_graphics).Run();

        Assert.Equal(status, result.Status);
        Assert.Equal(value, result.Value);
        Assert.Equal("ms-settings:display-advancedgraphics", result.SettingsUri);
    }

    [Fact]
    public void Gpu_scheduling_names_the_adapter_that_supports_it()
    {
        _graphics.Scheduling = [new GpuScheduling("Intel UHD", false, false), new GpuScheduling("NVIDIA GeForce RTX 4080", true, true)];

        Assert.Equal("NVIDIA GeForce RTX 4080", new HardwareSchedulingCheck(_graphics).Run().Detail);
    }

    [Fact]
    public void Gpu_scheduling_without_adapters_could_not_be_read()
    {
        Assert.Equal("Could not read", new HardwareSchedulingCheck(_graphics).Run().Value);
    }

    [Theory]
    [InlineData(true, CheckStatus.Good, "On")]
    [InlineData(false, CheckStatus.Info, "Off or not supported")]
    [InlineData(null, CheckStatus.Info, "Could not read")]
    public void Resizable_bar_follows_the_gpu_upload_heap(bool? upload, CheckStatus status, string value)
    {
        _graphics.UploadHeap = upload;

        var result = new ResizableBarCheck(_graphics).Run();

        Assert.Equal(status, result.Status);
        Assert.Equal(value, result.Value);
    }

    [Fact]
    public void Refresh_rate_below_the_maximum_at_this_resolution_is_worth_a_look()
    {
        _graphics.Modes = [new DisplayMode("AW2725DF", 2560, 1440, 144, 360), new DisplayMode("Dell P2419H", 1920, 1080, 60, 60)];

        var result = new RefreshRateCheck(_graphics).Run();

        Assert.Equal(CheckStatus.WorthALook, result.Status);
        Assert.Equal("144 Hz of 360 Hz", result.Value);
        Assert.Contains("AW2725DF", result.Detail, StringComparison.Ordinal);
        Assert.Equal("ms-settings:display-advanced", result.SettingsUri);
    }

    [Fact]
    public void Refresh_rate_at_the_maximum_is_good_and_tolerates_one_hertz()
    {
        _graphics.Modes = [new DisplayMode("AW2725DF", 2560, 1440, 359, 360)];

        var result = new RefreshRateCheck(_graphics).Run();

        Assert.Equal(CheckStatus.Good, result.Status);
        Assert.Equal("359 Hz", result.Value);
    }

    [Theory]
    [InlineData("SwapEffectUpgradeEnable=1;VRROptimizeEnable=1;", CheckStatus.Good, "On")]
    [InlineData("VRROptimizeEnable=0;", CheckStatus.Info, "Off")]
    [InlineData(null, CheckStatus.Info, "Windows default")]
    public void Variable_refresh_rate_reads_the_directx_user_setting(string? value, CheckStatus status, string shown)
    {
        if (value is not null)
        {
            _registry.Set(User, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", value);
        }

        var result = new VariableRefreshCheck(_registry).Run();

        Assert.Equal(status, result.Status);
        Assert.Equal(shown, result.Value);
    }

    [Fact]
    public void Overlays_are_information_only()
    {
        _graphics.Planes = [new DisplayPlanes { MonitorName = "AW2725DF", GdiName = @"\\.\DISPLAY1", Queried = true, MaxPlanes = 4 }];

        var result = new OverlayCheck(_graphics).Run();

        Assert.Equal(CheckStatus.Info, result.Status);
        Assert.Equal("4 planes", result.Value);
        Assert.Null(result.SettingsUri);
    }

    [Fact]
    public void Overlays_with_one_plane_say_not_supported()
    {
        _graphics.Planes = [new DisplayPlanes { MonitorName = "AW2725DF", GdiName = @"\\.\DISPLAY1", Queried = true, MaxPlanes = 1 }];

        Assert.Equal("Not supported", new OverlayCheck(_graphics).Run().Value);
    }

    [Fact]
    public void Driver_lists_real_adapters_from_the_display_class_key()
    {
        const string Class = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        _registry.Set(Machine, Class + @"\0000", "DriverDesc", "NVIDIA GeForce RTX 4080");
        _registry.Set(Machine, Class + @"\0000", "DriverVersion", "32.0.15.6094");
        _registry.Set(Machine, Class + @"\0000", "DriverDate", "9-12-2024");
        _registry.Set(Machine, Class + @"\0001", "DriverDesc", "Intel(R) UHD Graphics 770");
        _registry.Set(Machine, Class + @"\0001", "DriverVersion", "31.0.101.5186");
        _registry.Set(Machine, Class + @"\Properties", "Something", "x");

        var result = new GraphicsDriverCheck(_registry, _graphics).Run();

        Assert.Equal(CheckStatus.Info, result.Status);
        Assert.Equal("NVIDIA GeForce RTX 4080: 32.0.15.6094 (9-12-2024)", result.Value);
        Assert.Equal("NVIDIA GeForce RTX 4080: 32.0.15.6094 (9-12-2024)\nIntel(R) UHD Graphics 770: 31.0.101.5186", result.Detail);
    }

    [Fact]
    public void Driver_shows_only_adapters_present_now_and_the_basic_driver_last()
    {
        const string Class = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        _registry.Set(Machine, Class + @"\0000", "DriverDesc", "NVIDIA GeForce GTX 1060");
        _registry.Set(Machine, Class + @"\0000", "DriverVersion", "27.21.14.5671");
        _registry.Set(Machine, Class + @"\0001", "DriverDesc", "Microsoft Basic Display Adapter");
        _registry.Set(Machine, Class + @"\0002", "DriverDesc", "NVIDIA GeForce RTX 4070");
        _registry.Set(Machine, Class + @"\0002", "DriverVersion", "32.0.15.6094");
        _graphics.Adapters = ["Microsoft Basic Render Driver", "Microsoft Basic Display Adapter", "NVIDIA GeForce RTX 4070"];

        var result = new GraphicsDriverCheck(_registry, _graphics).Run();

        Assert.Equal("NVIDIA GeForce RTX 4070: 32.0.15.6094", result.Value);
        Assert.Equal("NVIDIA GeForce RTX 4070: 32.0.15.6094\nMicrosoft Basic Display Adapter", result.Detail);
    }

    [Theory]
    [InlineData(1, 1, CheckStatus.WorthALook, "On")]
    [InlineData(1, 0, CheckStatus.Good, "Off")]
    [InlineData(0, 1, CheckStatus.Good, "Off")]
    [InlineData(null, null, CheckStatus.Good, "Off")]
    public void Background_recording_on_is_worth_a_look(int? captures, int? background, CheckStatus status, string value)
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
        if (captures is { } c)
        {
            _registry.Set(User, Key, "AppCaptureEnabled", c);
        }

        if (background is { } b)
        {
            _registry.Set(User, Key, "HistoricalCaptureEnabled", b);
        }

        var result = new BackgroundRecordingCheck(_registry).Run();

        Assert.Equal(status, result.Status);
        Assert.Equal(value, result.Value);
        Assert.Equal("ms-settings:gaming-gamedvr", result.SettingsUri);
    }

    [Theory]
    [InlineData(1, "On")]
    [InlineData(0, "Off")]
    [InlineData(null, "Off")]
    public void Memory_integrity_is_information_only(int? enabled, string value)
    {
        if (enabled is { } e)
        {
            _registry.Set(Machine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", e);
        }

        var result = new MemoryIntegrityCheck(_registry).Run();

        Assert.Equal(CheckStatus.Info, result.Status);
        Assert.Equal(value, result.Value);
        Assert.Equal("windowsdefender://coreisolation", result.SettingsUri);
    }

    [Fact]
    public void Windows_version_reads_build_update_and_display_version()
    {
        const string Key = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        _registry.Set(Machine, Key, "CurrentBuildNumber", "26100");
        _registry.Set(Machine, Key, "UBR", 2605);
        _registry.Set(Machine, Key, "DisplayVersion", "24H2");

        var result = new WindowsVersionCheck(_registry).Run();

        Assert.Equal(CheckStatus.Info, result.Status);
        Assert.Equal("Windows 11 24H2 (build 26100.2605)", result.Value);
    }

    [Fact]
    public void Power_plan_names_the_active_plan()
    {
        var result = new PowerPlanCheck(new FakePower("Balanced")).Run();

        Assert.Equal(CheckStatus.Info, result.Status);
        Assert.Equal("Balanced", result.Value);
        Assert.Equal("ms-settings:powersleep", result.SettingsUri);
    }

    [Fact]
    public void Memory_below_its_rated_speed_is_worth_a_look()
    {
        var table = Smbios.Table(Smbios.Other(0), Smbios.MemoryDevice(16384, 6000, 4800, "DIMM_A2"), Smbios.MemoryDevice(16384, 6000, 4800, "DIMM_B2"));

        var result = new MemorySpeedCheck(new FakeFirmware(table)).Run();

        Assert.Equal(CheckStatus.WorthALook, result.Status);
        Assert.Equal("4800 MT/s of 6000 MT/s", result.Value);
        Assert.Contains("XMP or EXPO", result.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Memory_at_its_rated_speed_is_good()
    {
        var table = Smbios.Table(Smbios.MemoryDevice(16384, 6000, 6000));

        var result = new MemorySpeedCheck(new FakeFirmware(table)).Run();

        Assert.Equal(CheckStatus.Good, result.Status);
        Assert.Equal("6000 MT/s", result.Value);
    }

    [Fact]
    public void Memory_speed_without_a_table_could_not_be_read()
    {
        Assert.Equal("Could not read", new MemorySpeedCheck(new FakeFirmware()).Run().Value);
    }
}

public sealed class SystemCheckReportTests
{
    [Fact]
    public void Format_groups_rows_and_marks_the_ones_worth_a_look()
    {
        IReadOnlyList<SystemCheckResult> rows =
        [
            new("hags", CheckGroup.Graphics, "Hardware-accelerated GPU scheduling", CheckStatus.Good, "On", "NVIDIA", "ms-settings:x"),
            new("gameMode", CheckGroup.Windows, "Game Mode", CheckStatus.WorthALook, "Off", "Turn it on.\nSecond line.", null),
            new("powerPlan", CheckGroup.MemoryAndPower, "Power plan", CheckStatus.Info, "Balanced", null, null),
        ];

        var text = SystemCheckReport.Format(rows);

        Assert.Equal(
            """
            Graphics
              [ok]    Hardware-accelerated GPU scheduling: On
                      NVIDIA
            Windows
              [look]  Game Mode: Off
                      Turn it on.
                      Second line.
            Memory and power
              [info]  Power plan: Balanced

            1 worth a look.

            """.ReplaceLineEndings("\n"),
            text.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Group_titles_are_plain_words()
    {
        Assert.Equal("Memory and power", SystemCheckReport.GroupTitle(CheckGroup.MemoryAndPower));
        Assert.Equal("Display", SystemCheckReport.GroupTitle(CheckGroup.Display));
    }
}
