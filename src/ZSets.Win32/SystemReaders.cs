using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Graphics.Gdi;
using ZSets.Core.Display;
using ZSets.Core.SystemChecks;

namespace ZSets.Win32;

/// <summary>The PC check readers of this machine. All of them read as a normal user and change nothing.</summary>
public static class Win32SystemReaders
{
    /// <summary>Creates the readers.</summary>
    /// <returns>The readers.</returns>
    public static SystemReaders Create() =>
        new(new Win32RegistryReader(), new Win32GraphicsReader(), new Win32FirmwareReader(), new Win32PowerReader());
}

/// <summary>Registry values through <see cref="Registry"/> (64-bit view).</summary>
public sealed class Win32RegistryReader : IRegistryReader
{
    /// <inheritdoc />
    public object? GetValue(RegistryRoot root, string key, string name)
    {
        using var k = Open(root, key);
        return k?.GetValue(name);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetSubKeyNames(RegistryRoot root, string key)
    {
        using var k = Open(root, key);
        return k?.GetSubKeyNames() ?? [];
    }

    private static RegistryKey? Open(RegistryRoot root, string key)
    {
        using var hive = RegistryKey.OpenBaseKey(root == RegistryRoot.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);
        try
        {
            return hive.OpenSubKey(key, writable: false);
        }
        catch (System.Security.SecurityException)
        {
            // A key a normal user cannot read counts as missing; its subkeys may still be readable on their own.
            return null;
        }
    }
}

/// <summary>SMBIOS through <c>GetSystemFirmwareTable('RSMB')</c> (no privilege needed).</summary>
public sealed unsafe class Win32FirmwareReader : IFirmwareReader
{
    private const uint Rsmb = 0x52534D42;

    /// <inheritdoc />
    public byte[]? Smbios()
    {
        var size = PInvoke.GetSystemFirmwareTable((Windows.Win32.System.SystemInformation.FIRMWARE_TABLE_PROVIDER)Rsmb, 0, null, 0);
        if (size == 0)
        {
            return null;
        }

        var buffer = new byte[size];
        fixed (byte* b = buffer)
        {
            return PInvoke.GetSystemFirmwareTable((Windows.Win32.System.SystemInformation.FIRMWARE_TABLE_PROVIDER)Rsmb, 0, b, size) == size ? buffer : null;
        }
    }
}

/// <summary>The active power plan's name.</summary>
public sealed class Win32PowerReader : IPowerReader
{
    /// <inheritdoc />
    public string? ActivePlanName()
    {
        var power = new Win32PowerControl();
        var active = power.GetActiveScheme();
        if (!active.IsOk)
        {
            return null;
        }

        var name = power.GetSchemeName(active.Value);
        return name.IsOk ? name.Value : null;
    }
}

/// <summary>
/// Graphics card and displays: D3DKMT WDDM 2.7 caps (GPU scheduling), D3D12 <c>OPTIONS16</c> (GPU upload heap, which
/// needs Resizable BAR), <c>EnumDisplaySettingsW</c> (refresh rates) and <see cref="DisplayReader"/> (overlay planes).
/// </summary>
public sealed unsafe partial class Win32GraphicsReader : IGraphicsReader
{
    private const int KmtqaiTypeDriverDescription = 65;
    private const int KmtqaiTypeWddm27Caps = 70;
    private const int D3D12FeatureOptions16 = 45;
    private const int D3DFeatureLevel11 = 0xB000;
    private const int CheckFeatureSupportSlot = 13;
    private const int ReleaseSlot = 2;
    private static readonly Guid IidId3D12Device = new("189819f1-1db6-4b57-be54-1821339b85f7");

    /// <inheritdoc />
    public IReadOnlyList<GpuScheduling> HardwareScheduling() => ForEachAdapter(adapter =>
    {
        uint caps = 0;
        return Query(adapter, KmtqaiTypeWddm27Caps, &caps, sizeof(uint))
            ? new GpuScheduling(Description(adapter), (caps & 1) != 0, (caps & 2) != 0)
            : null;
    });

    /// <inheritdoc />
    public IReadOnlyList<string> AdapterNames() => ForEachAdapter(Description);

    /// <summary>Runs a query on every adapter D3DKMT lists and closes each handle; null answers are left out.</summary>
    private static List<T> ForEachAdapter<T>(Func<uint, T?> query)
        where T : class
    {
        var enumerate = new D3dkmtEnumAdapters2();
        if (D3DKMTEnumAdapters2(&enumerate) != 0 || enumerate.NumAdapters == 0)
        {
            return [];
        }

        var adapters = new D3dkmtAdapterInfo[enumerate.NumAdapters];
        fixed (D3dkmtAdapterInfo* a = adapters)
        {
            enumerate.Adapters = a;
            if (D3DKMTEnumAdapters2(&enumerate) != 0)
            {
                return [];
            }
        }

        var result = new List<T>();
        foreach (var adapter in adapters.AsSpan(0, (int)enumerate.NumAdapters))
        {
            try
            {
                if (query(adapter.Adapter) is { } value)
                {
                    result.Add(value);
                }
            }
            finally
            {
                var close = new D3dkmtCloseAdapter { Adapter = adapter.Adapter };
                _ = D3DKMTCloseAdapter(&close);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public bool? GpuUploadHeapSupported()
    {
        void* device = null;
        var iid = IidId3D12Device;
        try
        {
            if (D3D12CreateDevice(null, D3DFeatureLevel11, &iid, &device) < 0 || device is null)
            {
                return null;
            }
        }
        catch (DllNotFoundException)
        {
            return null;
        }

        try
        {
            var vtable = *(void***)device;
            var check = (delegate* unmanaged[Stdcall]<void*, int, void*, uint, int>)vtable[CheckFeatureSupportSlot];
            var options = default(D3d12FeatureDataOptions16);
            return check(device, D3D12FeatureOptions16, &options, (uint)sizeof(D3d12FeatureDataOptions16)) < 0 ? null : options.GpuUploadHeapSupported != 0;
        }
        finally
        {
            var vtable = *(void***)device;
            _ = ((delegate* unmanaged[Stdcall]<void*, uint>)vtable[ReleaseSlot])(device);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<DisplayMode> DisplayModes()
    {
        var result = new List<DisplayMode>();
        foreach (var display in DisplayReader.Read())
        {
            var current = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
            if (!PInvoke.EnumDisplaySettings(display.GdiName, ENUM_DISPLAY_SETTINGS_MODE.ENUM_CURRENT_SETTINGS, ref current))
            {
                continue;
            }

            var max = (int)current.dmDisplayFrequency;
            var mode = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
            for (uint i = 0; PInvoke.EnumDisplaySettings(display.GdiName, (ENUM_DISPLAY_SETTINGS_MODE)i, ref mode); i++)
            {
                if (mode.dmPelsWidth == current.dmPelsWidth && mode.dmPelsHeight == current.dmPelsHeight)
                {
                    max = Math.Max(max, (int)mode.dmDisplayFrequency);
                }
            }

            result.Add(new DisplayMode(display.MonitorName, (int)current.dmPelsWidth, (int)current.dmPelsHeight, (int)current.dmDisplayFrequency, max));
        }

        return result;
    }

    /// <inheritdoc />
    public IReadOnlyList<DisplayPlanes> Overlays() => DisplayReader.Read();

    private static bool Query(uint adapter, int type, void* data, int size)
    {
        var query = new D3dkmtQueryAdapterInfo { Adapter = adapter, Type = type, PrivateDriverData = data, PrivateDriverDataSize = (uint)size };
        return D3DKMTQueryAdapterInfo(&query) == 0;
    }

    private static string Description(uint adapter)
    {
        const int Chars = 4096;
        var buffer = new char[Chars];
        fixed (char* b = buffer)
        {
            if (!Query(adapter, KmtqaiTypeDriverDescription, b, Chars * sizeof(char)))
            {
                return "Graphics adapter";
            }
        }

        var end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end < 0 ? Chars : end);
    }

    // d3dkmthk.h / d3d12.h structures laid out by hand: CsWin32's metadata keeps D3DKMT in the WDK set.
    [StructLayout(LayoutKind.Sequential)]
    private struct D3dkmtAdapterInfo
    {
        public uint Adapter;
        public uint LuidLowPart;
        public int LuidHighPart;
        public uint NumOfSources;
        public int PresentMoveRegionsPreferred;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3dkmtEnumAdapters2
    {
        public uint NumAdapters;
        public D3dkmtAdapterInfo* Adapters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3dkmtCloseAdapter
    {
        public uint Adapter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3dkmtQueryAdapterInfo
    {
        public uint Adapter;
        public int Type;
        public void* PrivateDriverData;
        public uint PrivateDriverDataSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3d12FeatureDataOptions16
    {
        public int DynamicDepthBiasSupported;
        public int GpuUploadHeapSupported;
    }

    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTEnumAdapters2(D3dkmtEnumAdapters2* args);

    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTQueryAdapterInfo(D3dkmtQueryAdapterInfo* args);

    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTCloseAdapter(D3dkmtCloseAdapter* args);

    [LibraryImport("d3d12.dll")]
    private static partial int D3D12CreateDevice(void* adapter, int minimumFeatureLevel, Guid* riid, void** device);
}
