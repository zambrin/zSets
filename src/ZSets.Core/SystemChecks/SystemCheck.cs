using ZSets.Core.Display;

namespace ZSets.Core.SystemChecks;

/// <summary>What a PC check found (ui-design.md "PC check"). Only clear, common mistakes are worth a look.</summary>
public enum CheckStatus
{
    /// <summary>Set the way games like it.</summary>
    Good,

    /// <summary>A common mistake: the row says what to change and opens the Windows page.</summary>
    WorthALook,

    /// <summary>Information only, or the value could not be read.</summary>
    Info,
}

/// <summary>The groups of the PC check page, in page order.</summary>
public enum CheckGroup
{
    /// <summary>The graphics card and its driver.</summary>
    Graphics,

    /// <summary>Displays.</summary>
    Display,

    /// <summary>Windows settings.</summary>
    Windows,

    /// <summary>Memory and the power plan.</summary>
    MemoryAndPower,
}

/// <summary>One row of the PC check page.</summary>
/// <param name="Id">Stable id, such as <c>gameMode</c>.</param>
/// <param name="Group">The group it is shown in.</param>
/// <param name="Title">Plain name.</param>
/// <param name="Status">Good, worth a look or information.</param>
/// <param name="Value">Short value, such as "On" or "144 Hz of 240 Hz".</param>
/// <param name="Detail">More words: what to change, or where the value comes from; null when none.</param>
/// <param name="SettingsUri">The Windows page that changes it (<c>ms-settings:</c>), or null.</param>
public sealed record SystemCheckResult(string Id, CheckGroup Group, string Title, CheckStatus Status, string Value, string? Detail, string? SettingsUri);

/// <summary>One read-only check of the PC. Checks never change anything and never need elevation.</summary>
public interface ISystemCheck
{
    /// <summary>Stable id.</summary>
    string Id { get; }

    /// <summary>The group it is shown in.</summary>
    CheckGroup Group { get; }

    /// <summary>Plain name.</summary>
    string Title { get; }

    /// <summary>Reads the value now. Never throws: a value that cannot be read is Info "Could not read".</summary>
    /// <returns>The row.</returns>
    SystemCheckResult Run();
}

/// <summary>Where a registry value lives.</summary>
public enum RegistryRoot
{
    /// <summary><c>HKEY_CURRENT_USER</c>.</summary>
    CurrentUser,

    /// <summary><c>HKEY_LOCAL_MACHINE</c>.</summary>
    LocalMachine,
}

/// <summary>Reads registry values as a normal user.</summary>
public interface IRegistryReader
{
    /// <summary>A value, or null when the key or value is missing.</summary>
    /// <param name="root">The hive.</param>
    /// <param name="key">The key path under the hive.</param>
    /// <param name="name">The value name.</param>
    /// <returns><c>int</c>, <c>long</c>, <c>string</c> or <c>byte[]</c>, or null.</returns>
    object? GetValue(RegistryRoot root, string key, string name);

    /// <summary>The names of a key's subkeys; empty when the key is missing.</summary>
    /// <param name="root">The hive.</param>
    /// <param name="key">The key path under the hive.</param>
    /// <returns>The names.</returns>
    IReadOnlyList<string> GetSubKeyNames(RegistryRoot root, string key);
}

/// <summary>Hardware-accelerated GPU scheduling of one adapter (D3DKMT WDDM 2.7 caps).</summary>
/// <param name="Adapter">Adapter name.</param>
/// <param name="Supported">The GPU and driver support it.</param>
/// <param name="Enabled">It is on now.</param>
public sealed record GpuScheduling(string Adapter, bool Supported, bool Enabled);

/// <summary>An active display's refresh rate.</summary>
/// <param name="Name">Monitor name.</param>
/// <param name="Width">Current width.</param>
/// <param name="Height">Current height.</param>
/// <param name="CurrentHz">Current refresh rate.</param>
/// <param name="MaxHz">Highest refresh rate Windows offers at the current resolution.</param>
public sealed record DisplayMode(string Name, int Width, int Height, int CurrentHz, int MaxHz);

/// <summary>Reads the graphics card and displays.</summary>
public interface IGraphicsReader
{
    /// <summary>GPU scheduling of every adapter.</summary>
    /// <returns>One entry per adapter; empty when none could be read.</returns>
    IReadOnlyList<GpuScheduling> HardwareScheduling();

    /// <summary>Names of the graphics adapters present now (D3DKMT driver descriptions).</summary>
    /// <returns>The names; empty when they cannot be read.</returns>
    IReadOnlyList<string> AdapterNames();

    /// <summary>D3D12 <c>OPTIONS16.GPUUploadHeapSupported</c> of the default adapter, which needs Resizable BAR.</summary>
    /// <returns>The flag, or null when D3D12 cannot say (old Windows or driver).</returns>
    bool? GpuUploadHeapSupported();

    /// <summary>Refresh rate of each active display.</summary>
    /// <returns>The displays.</returns>
    IReadOnlyList<DisplayMode> DisplayModes();

    /// <summary>Overlay planes of each active display (ADR-0018).</summary>
    /// <returns>The displays.</returns>
    IReadOnlyList<DisplayPlanes> Overlays();
}

/// <summary>Reads firmware tables.</summary>
public interface IFirmwareReader
{
    /// <summary>The raw SMBIOS table (<c>GetSystemFirmwareTable('RSMB')</c>), or null.</summary>
    /// <returns>The bytes, RawSMBIOSData header included.</returns>
    byte[]? Smbios();
}

/// <summary>Reads the power plan.</summary>
public interface IPowerReader
{
    /// <summary>The active power plan's name, or null.</summary>
    /// <returns>The name.</returns>
    string? ActivePlanName();
}

/// <summary>The readers the checks use.</summary>
/// <param name="Registry">Registry.</param>
/// <param name="Graphics">Graphics card and displays.</param>
/// <param name="Firmware">Firmware tables.</param>
/// <param name="Power">Power plan.</param>
public sealed record SystemReaders(IRegistryReader Registry, IGraphicsReader Graphics, IFirmwareReader Firmware, IPowerReader Power);

/// <summary>A check: id, group, title and how to read it. <see cref="Run"/> turns any failure into "Could not read".</summary>
public abstract class SystemCheck : ISystemCheck
{
    /// <summary>The value of a check that could not be read.</summary>
    public const string CouldNotRead = "Could not read";

    /// <inheritdoc />
    public abstract string Id { get; }

    /// <inheritdoc />
    public abstract CheckGroup Group { get; }

    /// <inheritdoc />
    public abstract string Title { get; }

    /// <summary>The Windows page that changes it, or null.</summary>
    protected virtual string? SettingsUri => null;

    /// <inheritdoc />
    public SystemCheckResult Run()
    {
        try
        {
            return Read() ?? Result(CheckStatus.Info, CouldNotRead);
        }
#pragma warning disable CA1031 // A reader may fail in many ways (access, missing DLL, old driver); the row says so.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            return Result(CheckStatus.Info, CouldNotRead, ex.Message);
        }
    }

    /// <summary>Reads the value.</summary>
    /// <returns>The row, or null when it cannot be read.</returns>
    protected abstract SystemCheckResult? Read();

    /// <summary>Builds this check's row.</summary>
    /// <param name="status">Status.</param>
    /// <param name="value">Value.</param>
    /// <param name="detail">More words, or null.</param>
    /// <returns>The row.</returns>
    protected SystemCheckResult Result(CheckStatus status, string value, string? detail = null) =>
        new(Id, Group, Title, status, value, detail, SettingsUri);
}
