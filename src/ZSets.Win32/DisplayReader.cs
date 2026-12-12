using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Devices.Display;
using Windows.Win32.Foundation;
using ZSets.Core.Display;

namespace ZSets.Win32;

/// <summary>
/// Lists active displays and their multiplane overlay planes: <c>QueryDisplayConfig</c> for the paths, then
/// <c>D3DKMTOpenAdapterFromLuid</c> and <c>D3DKMTGetMultiPlaneOverlayCaps</c> (gdi32, user mode, no privilege) for
/// each one. Read only.
/// </summary>
public static unsafe partial class DisplayReader
{
    /// <summary>Reads every active display path.</summary>
    /// <returns>Displays in the order Windows lists them.</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">The display configuration cannot be read.</exception>
    public static IReadOnlyList<DisplayPlanes> Read()
    {
        DISPLAYCONFIG_PATH_INFO[] paths;
        DISPLAYCONFIG_MODE_INFO[] modes;
        while (true)
        {
            Check(PInvoke.GetDisplayConfigBufferSizes(QUERY_DISPLAY_CONFIG_FLAGS.QDC_ONLY_ACTIVE_PATHS, out var pathCount, out var modeCount));
            paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            WIN32_ERROR error;
            fixed (DISPLAYCONFIG_PATH_INFO* p = paths)
            fixed (DISPLAYCONFIG_MODE_INFO* m = modes)
            {
                error = PInvoke.QueryDisplayConfig(QUERY_DISPLAY_CONFIG_FLAGS.QDC_ONLY_ACTIVE_PATHS, &pathCount, p, &modeCount, m, null);
            }

            if (error == WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER)
            {
                continue;
            }

            Check(error);
            Array.Resize(ref paths, (int)pathCount);
            Array.Resize(ref modes, (int)modeCount);
            break;
        }

        var result = new List<DisplayPlanes>();
        foreach (var path in paths)
        {
            var target = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
            target.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            target.header.size = (uint)sizeof(DISPLAYCONFIG_TARGET_DEVICE_NAME);
            target.header.adapterId = path.targetInfo.adapterId;
            target.header.id = path.targetInfo.id;
            var monitor = PInvoke.DisplayConfigGetDeviceInfo(&target.header) == 0 && target.flags.Anonymous.Anonymous.friendlyNameFromEdid
                ? target.monitorFriendlyDeviceName.ToString()
                : "Unknown monitor";

            var adapter = new DISPLAYCONFIG_ADAPTER_NAME();
            adapter.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADAPTER_NAME;
            adapter.header.size = (uint)sizeof(DISPLAYCONFIG_ADAPTER_NAME);
            adapter.header.adapterId = path.targetInfo.adapterId;
            var adapterPath = PInvoke.DisplayConfigGetDeviceInfo(&adapter.header) == 0 ? adapter.adapterDevicePath.ToString() : string.Empty;

            var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            source.header.type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            source.header.size = (uint)sizeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME);
            source.header.adapterId = path.sourceInfo.adapterId;
            source.header.id = path.sourceInfo.id;
            var gdi = PInvoke.DisplayConfigGetDeviceInfo(&source.header) == 0 ? source.viewGdiDeviceName.ToString() : "?";

            var (width, height) = SourceSize(path, modes);
            var refresh = path.targetInfo.refreshRate.Denominator == 0
                ? 0
                : (double)path.targetInfo.refreshRate.Numerator / path.targetInfo.refreshRate.Denominator;

            var planes = new DisplayPlanes
            {
                MonitorName = monitor,
                GdiName = gdi,
                AdapterPath = adapterPath,
                Width = width,
                Height = height,
                RefreshHz = Math.Round(refresh, 2),
            };
            result.Add(QueryPlanes(planes, path.sourceInfo.adapterId, path.sourceInfo.id));
        }

        return result;
    }

    private static (int Width, int Height) SourceSize(DISPLAYCONFIG_PATH_INFO path, DISPLAYCONFIG_MODE_INFO[] modes)
    {
        var index = path.sourceInfo.Anonymous.modeInfoIdx;
        if (index == uint.MaxValue || index >= modes.Length || modes[index].infoType != DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
        {
            return (0, 0);
        }

        var source = modes[index].Anonymous.sourceMode;
        return ((int)source.width, (int)source.height);
    }

    private static DisplayPlanes QueryPlanes(DisplayPlanes display, LUID adapterLuid, uint sourceId)
    {
        var open = new D3dkmtOpenAdapterFromLuid { AdapterLowPart = adapterLuid.LowPart, AdapterHighPart = adapterLuid.HighPart };
        if (D3DKMTOpenAdapterFromLuid(&open) != 0)
        {
            return display;
        }

        try
        {
            var caps = new D3dkmtGetMultiPlaneOverlayCaps { Adapter = open.Adapter, VidPnSourceId = sourceId };
            if (D3DKMTGetMultiPlaneOverlayCaps(&caps) != 0)
            {
                return display;
            }

            return display with
            {
                Queried = true,
                MaxPlanes = caps.MaxPlanes,
                MaxRgbPlanes = caps.MaxRgbPlanes,
                MaxYuvPlanes = caps.MaxYuvPlanes,
                MaxStretch = caps.MaxStretchFactor,
                MaxShrink = caps.MaxShrinkFactor,
                Caps = (MpoCaps)(caps.OverlayCaps & 0xFFF),
            };
        }
        finally
        {
            var close = new D3dkmtCloseAdapter { Adapter = open.Adapter };
            _ = D3DKMTCloseAdapter(&close);
        }
    }

    private static void Check(WIN32_ERROR error)
    {
        if (error != WIN32_ERROR.ERROR_SUCCESS)
        {
            throw new System.ComponentModel.Win32Exception((int)error);
        }
    }

    // d3dkmthk.h structures, laid out by hand (all 4-byte fields): CsWin32's metadata keeps D3DKMT in the WDK set.
    [StructLayout(LayoutKind.Sequential)]
    private struct D3dkmtOpenAdapterFromLuid
    {
        public uint AdapterLowPart;
        public int AdapterHighPart;
        public uint Adapter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3dkmtCloseAdapter
    {
        public uint Adapter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3dkmtGetMultiPlaneOverlayCaps
    {
        public uint Adapter;
        public uint VidPnSourceId;
        public uint MaxPlanes;
        public uint MaxRgbPlanes;
        public uint MaxYuvPlanes;
        public uint OverlayCaps;
        public float MaxStretchFactor;
        public float MaxShrinkFactor;
    }

    [LibraryImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int D3DKMTOpenAdapterFromLuid(D3dkmtOpenAdapterFromLuid* args);

    [LibraryImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int D3DKMTCloseAdapter(D3dkmtCloseAdapter* args);

    [LibraryImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int D3DKMTGetMultiPlaneOverlayCaps(D3dkmtGetMultiPlaneOverlayCaps* args);
}
