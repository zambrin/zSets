using ZSets.Core.Display;
using ZSets.Core.SystemChecks;

namespace ZSets.Core.Tests.SystemChecks;

internal sealed class FakeRegistry : IRegistryReader
{
    public Dictionary<(RegistryRoot, string, string), object> Values { get; } = [];

    public Dictionary<(RegistryRoot, string), List<string>> SubKeys { get; } = [];

    public Exception? Fail { get; set; }

    public void Set(RegistryRoot root, string key, string name, object value)
    {
        Values[(root, key, name)] = value;
        var parent = key[..Math.Max(0, key.LastIndexOf('\\'))];
        var child = key[(key.LastIndexOf('\\') + 1)..];
        if (!SubKeys.TryGetValue((root, parent), out var list))
        {
            SubKeys[(root, parent)] = list = [];
        }

        if (!list.Contains(child))
        {
            list.Add(child);
        }
    }

    public object? GetValue(RegistryRoot root, string key, string name) =>
        Fail is { } ex ? throw ex : Values.GetValueOrDefault((root, key, name));

    public IReadOnlyList<string> GetSubKeyNames(RegistryRoot root, string key) =>
        Fail is { } ex ? throw ex : SubKeys.GetValueOrDefault((root, key)) ?? [];
}

internal sealed class FakeGraphics : IGraphicsReader
{
    public IReadOnlyList<GpuScheduling> Scheduling { get; set; } = [];

    public IReadOnlyList<string> Adapters { get; set; } = [];

    public IReadOnlyList<string> AdapterNames() => Adapters;

    public bool? UploadHeap { get; set; }

    public IReadOnlyList<DisplayMode> Modes { get; set; } = [];

    public IReadOnlyList<DisplayPlanes> Planes { get; set; } = [];

    public IReadOnlyList<GpuScheduling> HardwareScheduling() => Scheduling;

    public bool? GpuUploadHeapSupported() => UploadHeap;

    public IReadOnlyList<DisplayMode> DisplayModes() => Modes;

    public IReadOnlyList<DisplayPlanes> Overlays() => Planes;
}

internal sealed class FakeFirmware(byte[]? smbios = null) : IFirmwareReader
{
    public byte[]? Smbios() => smbios;
}

internal sealed class FakePower(string? name) : IPowerReader
{
    public string? ActivePlanName() => name;
}

/// <summary>Builds an SMBIOS table (the RawSMBIOSData header and structures) for the memory speed check.</summary>
internal static class Smbios
{
    /// <summary>A type 17 memory device of SMBIOS 3.x (0x5C bytes formatted area).</summary>
    public static byte[] MemoryDevice(ushort sizeMb, ushort speed, ushort configured, string locator = "DIMM_A1", uint extendedSpeed = 0, uint extendedConfigured = 0)
    {
        var formatted = new byte[0x5C];
        formatted[0] = 17;
        formatted[1] = 0x5C;
        BitConverter.GetBytes(sizeMb).CopyTo(formatted, 0x0C);
        formatted[0x10] = 1; // device locator: string 1
        BitConverter.GetBytes(speed).CopyTo(formatted, 0x15);
        BitConverter.GetBytes(configured).CopyTo(formatted, 0x20);
        BitConverter.GetBytes(extendedSpeed).CopyTo(formatted, 0x54);
        BitConverter.GetBytes(extendedConfigured).CopyTo(formatted, 0x58);
        return [.. formatted, .. System.Text.Encoding.ASCII.GetBytes(locator), 0, 0];
    }

    /// <summary>Any other structure, with no strings.</summary>
    public static byte[] Other(byte type) => [type, 4, 0, 0, 0, 0];

    public static byte[] Table(params byte[][] structures) => Table(3, 4, structures);

    public static byte[] Table(byte major, byte minor, params byte[][] structures)
    {
        var data = structures.SelectMany(s => s).Concat(new byte[] { 127, 4, 0, 0, 0, 0 }).ToArray();
        return [0, major, minor, 0, .. BitConverter.GetBytes((uint)data.Length), .. data];
    }
}
