using System.Globalization;
using ZSets.Core.Display;

namespace ZSets.Core.SystemChecks;

/// <summary>The checks of the PC check page in page order (ui-design.md "PC check").</summary>
public static class SystemCheckList
{
    /// <summary>Creates every check.</summary>
    /// <param name="readers">The readers.</param>
    /// <returns>The checks.</returns>
    public static IReadOnlyList<ISystemCheck> Create(SystemReaders readers)
    {
        ArgumentNullException.ThrowIfNull(readers);
        return
        [
            new HardwareSchedulingCheck(readers.Graphics),
            new ResizableBarCheck(readers.Graphics),
            new GraphicsDriverCheck(readers.Registry, readers.Graphics),
            new RefreshRateCheck(readers.Graphics),
            new VariableRefreshCheck(readers.Registry),
            new OverlayCheck(readers.Graphics),
            new GameModeCheck(readers.Registry),
            new BackgroundRecordingCheck(readers.Registry),
            new MemoryIntegrityCheck(readers.Registry),
            new WindowsVersionCheck(readers.Registry),
            new MemorySpeedCheck(readers.Firmware),
            new PowerPlanCheck(readers.Power),
        ];
    }

    /// <summary>Runs checks one after the other (each one is quick and read only).</summary>
    /// <param name="checks">The checks.</param>
    /// <returns>The rows.</returns>
    public static IReadOnlyList<SystemCheckResult> RunAll(IEnumerable<ISystemCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        return [.. checks.Select(c => c.Run())];
    }

    internal static int? AsInt(object? value) => value switch
    {
        int i => i,
        long l => (int)l,
        string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) => i,
        _ => null,
    };
}

/// <summary>Windows Game Mode: <c>HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled</c> (missing = on).</summary>
/// <param name="registry">Registry.</param>
public sealed class GameModeCheck(IRegistryReader registry) : SystemCheck
{
    /// <inheritdoc />
    public override string Id => "gameMode";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.Windows;

    /// <inheritdoc />
    public override string Title => "Game Mode";

    /// <inheritdoc />
    protected override string? SettingsUri => "ms-settings:gaming-gamemode";

    /// <inheritdoc />
    protected override SystemCheckResult? Read() =>
        SystemCheckList.AsInt(registry.GetValue(RegistryRoot.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled")) == 0
            ? Result(CheckStatus.WorthALook, "Off", "Windows Game Mode gives the game priority over background work. Turn it on in Settings.")
            : Result(CheckStatus.Good, "On");
}

/// <summary>Hardware-accelerated GPU scheduling from the WDDM 2.7 caps of each adapter.</summary>
/// <param name="graphics">Graphics reader.</param>
public sealed class HardwareSchedulingCheck(IGraphicsReader graphics) : SystemCheck
{
    /// <inheritdoc />
    public override string Id => "hags";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.Graphics;

    /// <inheritdoc />
    public override string Title => "Hardware-accelerated GPU scheduling";

    /// <inheritdoc />
    protected override string? SettingsUri => "ms-settings:display-advancedgraphics";

    /// <inheritdoc />
    protected override SystemCheckResult? Read()
    {
        var adapters = graphics.HardwareScheduling();
        if (adapters.Count == 0)
        {
            return null;
        }

        if (adapters.FirstOrDefault(a => a.Supported) is not { } gpu)
        {
            return Result(CheckStatus.Info, "Not supported by your graphics card");
        }

        return gpu.Enabled
            ? Result(CheckStatus.Good, "On", gpu.Adapter)
            : Result(CheckStatus.WorthALook, "Off", gpu.Adapter);
    }
}

/// <summary>
/// Resizable BAR through D3D12 <c>GPUUploadHeapSupported</c>, which needs it. False can also mean an older driver or
/// Windows, so it is information, never a warning.
/// </summary>
/// <param name="graphics">Graphics reader.</param>
public sealed class ResizableBarCheck(IGraphicsReader graphics) : SystemCheck
{
    /// <inheritdoc />
    public override string Id => "rebar";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.Graphics;

    /// <inheritdoc />
    public override string Title => "Resizable BAR";

    /// <inheritdoc />
    protected override SystemCheckResult? Read() => graphics.GpuUploadHeapSupported() switch
    {
        true => Result(CheckStatus.Good, "On"),
        false => Result(CheckStatus.Info, "Off or not supported", "Resizable BAR is a BIOS setting (also called Smart Access Memory). Windows reports it only with recent graphics drivers."),
        null => null,
    };
}

/// <summary>
/// Graphics driver version and date from the display adapter class key (information only). The key keeps an entry for
/// every adapter ever installed, so only adapters present now are shown, and Microsoft's basic driver comes last.
/// </summary>
/// <param name="registry">Registry.</param>
/// <param name="graphics">Graphics reader, for the adapters present now.</param>
public sealed class GraphicsDriverCheck(IRegistryReader registry, IGraphicsReader graphics) : SystemCheck
{
    private const string ClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <inheritdoc />
    public override string Id => "driver";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.Graphics;

    /// <inheritdoc />
    public override string Title => "Graphics driver";

    /// <inheritdoc />
    protected override SystemCheckResult? Read()
    {
        var present = graphics.AdapterNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lines = new List<(bool Basic, string Text)>();
        foreach (var sub in registry.GetSubKeyNames(RegistryRoot.LocalMachine, ClassKey).Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)).Order(StringComparer.Ordinal))
        {
            var key = ClassKey + "\\" + sub;
            if (registry.GetValue(RegistryRoot.LocalMachine, key, "DriverDesc") is not string { Length: > 0 } name
                || (present.Count > 0 && !present.Contains(name)))
            {
                continue;
            }

            var version = registry.GetValue(RegistryRoot.LocalMachine, key, "DriverVersion") as string;
            var date = registry.GetValue(RegistryRoot.LocalMachine, key, "DriverDate") as string;
            var basic = name.StartsWith("Microsoft Basic", StringComparison.OrdinalIgnoreCase);
            lines.Add((basic, name + (version is null ? "" : ": " + version) + (date is null ? "" : $" ({date})")));
        }

        var ordered = lines.OrderBy(l => l.Basic).Select(l => l.Text).ToList();
        return ordered.Count == 0 ? null : Result(CheckStatus.Info, ordered[0], string.Join('\n', ordered));
    }
}

/// <summary>Refresh rate of each display against the highest one at its resolution.</summary>
/// <param name="graphics">Graphics reader.</param>
public sealed class RefreshRateCheck(IGraphicsReader graphics) : SystemCheck
{
    /// <inheritdoc />
    public override string Id => "refresh";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.Display;

    /// <inheritdoc />
    public override string Title => "Refresh rate";

    /// <inheritdoc />
    protected override string? SettingsUri => "ms-settings:display-advanced";

    /// <inheritdoc />
    protected override SystemCheckResult? Read()
    {
        var displays = graphics.DisplayModes();
        if (displays.Count == 0)
        {
            return null;
        }

        // 59 Hz next to 60 Hz is the same mode (59.94): one hertz is not worth a look.
        var low = displays.Where(d => d.MaxHz - d.CurrentHz > 1).ToList();
        var detail = string.Join('\n', displays.Select(d => $"{d.Name}: {d.CurrentHz} Hz, up to {d.MaxHz} Hz at {d.Width} x {d.Height}"));
        if (low.Count > 0)
        {
            return Result(CheckStatus.WorthALook, $"{low[0].CurrentHz} Hz of {low[0].MaxHz} Hz", detail);
        }

        return Result(CheckStatus.Good, $"{displays[0].CurrentHz} Hz", detail);
    }
}

/// <summary>Windows' variable refresh rate setting (<c>DirectXUserGlobalSettings</c> <c>VRROptimizeEnable</c>).</summary>
/// <param name="registry">Registry.</param>
public sealed class VariableRefreshCheck(IRegistryReader registry) : SystemCheck
{
    /// <inheritdoc />
    public override string Id => "vrr";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.Display;

    /// <inheritdoc />
    public override string Title => "Variable refresh rate";

    /// <inheritdoc />
    protected override string? SettingsUri => "ms-settings:display-advancedgraphics";

    /// <inheritdoc />
    protected override SystemCheckResult? Read()
    {
        var settings = registry.GetValue(RegistryRoot.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings") as string;
        var value = settings?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2 && p[0].Equals("VRROptimizeEnable", StringComparison.OrdinalIgnoreCase))
            .Select(p => p[1])
            .LastOrDefault();
        return value switch
        {
            "1" => Result(CheckStatus.Good, "On"),
            "0" => Result(CheckStatus.Info, "Off", "Windows shows this switch only for displays that support variable refresh rate."),
            _ => Result(CheckStatus.Info, "Windows default"),
        };
    }
}

/// <summary>Multiplane overlay planes per display (ADR-0018), information only.</summary>
/// <param name="graphics">Graphics reader.</param>
public sealed class OverlayCheck(IGraphicsReader graphics) : SystemCheck
{
    /// <inheritdoc />
    public override string Id => "mpo";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.Display;

    /// <inheritdoc />
    public override string Title => "Multiplane overlays";

    /// <inheritdoc />
    protected override SystemCheckResult? Read()
    {
        var displays = graphics.Overlays().Where(d => d.Queried).ToList();
        if (displays.Count == 0)
        {
            return null;
        }

        static string Planes(DisplayPlanes d) => d.MaxPlanes > 1 ? $"{d.MaxPlanes} planes" : "Not supported";
        return Result(CheckStatus.Info, Planes(displays[0]), string.Join('\n', displays.Select(d => $"{d.MonitorName}: {Planes(d)}")));
    }
}

/// <summary>Game Bar background recording ("Record what happened"), which costs frames while on.</summary>
/// <param name="registry">Registry.</param>
public sealed class BackgroundRecordingCheck(IRegistryReader registry) : SystemCheck
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";

    /// <inheritdoc />
    public override string Id => "gameDvr";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.Windows;

    /// <inheritdoc />
    public override string Title => "Background recording";

    /// <inheritdoc />
    protected override string? SettingsUri => "ms-settings:gaming-gamedvr";

    /// <inheritdoc />
    protected override SystemCheckResult? Read()
    {
        var captures = SystemCheckList.AsInt(registry.GetValue(RegistryRoot.CurrentUser, Key, "AppCaptureEnabled"));
        var background = SystemCheckList.AsInt(registry.GetValue(RegistryRoot.CurrentUser, Key, "HistoricalCaptureEnabled"));
        return captures != 0 && background == 1
            ? Result(CheckStatus.WorthALook, "On", "\"Record what happened\" keeps recording while you play. Turn it off in Settings unless you use it.")
            : Result(CheckStatus.Good, "Off");
    }
}

/// <summary>Memory integrity (HVCI), information only: zSets never suggests turning security off.</summary>
/// <param name="registry">Registry.</param>
public sealed class MemoryIntegrityCheck(IRegistryReader registry) : SystemCheck
{
    /// <inheritdoc />
    public override string Id => "memoryIntegrity";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.Windows;

    /// <inheritdoc />
    public override string Title => "Memory integrity";

    /// <inheritdoc />
    protected override string? SettingsUri => "windowsdefender://coreisolation";

    /// <inheritdoc />
    protected override SystemCheckResult? Read() =>
        SystemCheckList.AsInt(registry.GetValue(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled")) == 1
            ? Result(CheckStatus.Info, "On", "A Windows security feature. zSets shows it for your information only.")
            : Result(CheckStatus.Info, "Off");
}

/// <summary>Windows version from <c>CurrentVersion</c> (build, update and display version).</summary>
/// <param name="registry">Registry.</param>
public sealed class WindowsVersionCheck(IRegistryReader registry) : SystemCheck
{
    private const string Key = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    /// <inheritdoc />
    public override string Id => "windows";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.Windows;

    /// <inheritdoc />
    public override string Title => "Windows version";

    /// <inheritdoc />
    protected override string? SettingsUri => "ms-settings:windowsupdate";

    /// <inheritdoc />
    protected override SystemCheckResult? Read()
    {
        if (SystemCheckList.AsInt(registry.GetValue(RegistryRoot.LocalMachine, Key, "CurrentBuildNumber")) is not { } build)
        {
            return null;
        }

        var ubr = SystemCheckList.AsInt(registry.GetValue(RegistryRoot.LocalMachine, Key, "UBR"));
        var display = registry.GetValue(RegistryRoot.LocalMachine, Key, "DisplayVersion") as string;
        var name = build >= 22000 ? "Windows 11" : "Windows 10";
        var value = string.Create(CultureInfo.InvariantCulture, $"{name}{(display is null ? "" : " " + display)} (build {build}{(ubr is { } u ? "." + u.ToString(CultureInfo.InvariantCulture) : "")})");
        return Result(CheckStatus.Info, value);
    }
}

/// <summary>Memory speed against the modules' rating (XMP or EXPO off), from SMBIOS type 17.</summary>
/// <param name="firmware">Firmware reader.</param>
public sealed class MemorySpeedCheck(IFirmwareReader firmware) : SystemCheck
{
    /// <inheritdoc />
    public override string Id => "memorySpeed";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.MemoryAndPower;

    /// <inheritdoc />
    public override string Title => "Memory speed";

    /// <inheritdoc />
    protected override SystemCheckResult? Read()
    {
        if (firmware.Smbios() is not { } table)
        {
            return null;
        }

        var modules = SmbiosMemory.Parse(table).Where(m => m.ConfiguredMts > 0).ToList();
        if (modules.Count == 0)
        {
            return null;
        }

        var running = modules.Min(m => m.ConfiguredMts);
        var rated = modules.Min(m => m.RatedMts > 0 ? m.RatedMts : m.ConfiguredMts);
        var detail = string.Join('\n', modules.Select(m => $"{m.Locator}: {m.ConfiguredMts} MT/s, rated {m.RatedMts} MT/s"));
        return running < rated
            ? Result(CheckStatus.WorthALook, $"{running} MT/s of {rated} MT/s", "Your memory runs below its rated speed. Turn on XMP or EXPO in the BIOS to use it.\n" + detail)
            : Result(CheckStatus.Good, $"{running} MT/s", detail);
    }
}

/// <summary>The active power plan (information only; zSets switches it only while a game plays).</summary>
/// <param name="power">Power reader.</param>
public sealed class PowerPlanCheck(IPowerReader power) : SystemCheck
{
    /// <inheritdoc />
    public override string Id => "powerPlan";

    /// <inheritdoc />
    public override CheckGroup Group => CheckGroup.MemoryAndPower;

    /// <inheritdoc />
    public override string Title => "Power plan";

    /// <inheritdoc />
    protected override string? SettingsUri => "ms-settings:powersleep";

    /// <inheritdoc />
    protected override SystemCheckResult? Read() =>
        power.ActivePlanName() is { Length: > 0 } name ? Result(CheckStatus.Info, name, "Boost while playing switches the plan only while a game runs.") : null;
}
