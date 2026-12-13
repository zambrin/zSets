using System.Globalization;
using System.Text;

namespace ZSets.Core.Display;

/// <summary>Multiplane overlay capability flags (<c>D3DKMT_MULTIPLANE_OVERLAY_CAPS</c>, bit order as in d3dkmthk.h).</summary>
[Flags]
public enum MpoCaps : uint
{
    /// <summary>None.</summary>
    None = 0,
    /// <summary>Full rotation.</summary>
    Rotation = 1 << 0,
    /// <summary>Rotation, but not with independent flip.</summary>
    RotationWithoutIndependentFlip = 1 << 1,
    /// <summary>Vertical flip.</summary>
    VerticalFlip = 1 << 2,
    /// <summary>Horizontal flip.</summary>
    HorizontalFlip = 1 << 3,
    /// <summary>Stretches RGB planes.</summary>
    StretchRgb = 1 << 4,
    /// <summary>Stretches YUV planes.</summary>
    StretchYuv = 1 << 5,
    /// <summary>Bilinear filter.</summary>
    BilinearFilter = 1 << 6,
    /// <summary>Better than bilinear filter.</summary>
    HighFilter = 1 << 7,
    /// <summary>Planes shared between displays.</summary>
    Shared = 1 << 8,
    /// <summary>Immediate (tearing) flips on the plane.</summary>
    Immediate = 1 << 9,
    /// <summary>Plane 0 only for virtual modes.</summary>
    Plane0ForVirtualModeOnly = 1 << 10,
    /// <summary>Driver supports the WDDM 2.2 MPO DDIs.</summary>
    Version3DdiSupport = 1 << 11,
}

/// <summary>One active display and its overlay planes, from <c>D3DKMTGetMultiPlaneOverlayCaps</c>.</summary>
public sealed record DisplayPlanes
{
    /// <summary>Monitor name from EDID, or "Unknown".</summary>
    public required string MonitorName { get; init; }

    /// <summary>GDI device name, such as <c>\\.\DISPLAY1</c>.</summary>
    public required string GdiName { get; init; }

    /// <summary>Adapter device path.</summary>
    public string AdapterPath { get; init; } = string.Empty;

    /// <summary>Active width in pixels (0 when unknown).</summary>
    public int Width { get; init; }

    /// <summary>Active height in pixels.</summary>
    public int Height { get; init; }

    /// <summary>Refresh rate in Hz (0 when unknown).</summary>
    public double RefreshHz { get; init; }

    /// <summary>True when the query succeeded; otherwise the plane fields are zero.</summary>
    public bool Queried { get; init; }

    /// <summary>Total planes, the primary plane included.</summary>
    public uint MaxPlanes { get; init; }

    /// <summary>Planes that take RGB.</summary>
    public uint MaxRgbPlanes { get; init; }

    /// <summary>Planes that take YUV.</summary>
    public uint MaxYuvPlanes { get; init; }

    /// <summary>Largest stretch factor.</summary>
    public float MaxStretch { get; init; }

    /// <summary>Largest shrink factor.</summary>
    public float MaxShrink { get; init; }

    /// <summary>Capability flags.</summary>
    public MpoCaps Caps { get; init; }

    /// <summary>MPO counts as supported with more than one plane (the rule Special K's launcher uses).</summary>
    public bool MpoSupported => MaxPlanes > 1;
}

/// <summary>Text for <c>zsets display</c>.</summary>
public static class DisplayReport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Formats displays and the MPO registry values.</summary>
    /// <param name="displays">Active displays.</param>
    /// <param name="values">Registry data per value (null = absent), or null when it could not be read.</param>
    /// <returns>Text.</returns>
    public static string Format(IReadOnlyList<DisplayPlanes> displays, IReadOnlyDictionary<MpoValue, uint?>? values)
    {
        ArgumentNullException.ThrowIfNull(displays);
        var sb = new StringBuilder();
        if (displays.Count == 0)
        {
            sb.AppendLine("No active display found.");
        }

        foreach (var d in displays)
        {
            var mode = d.Width > 0 ? string.Create(Inv, $" · {d.Width} x {d.Height} @ {d.RefreshHz:0.##} Hz") : string.Empty;
            sb.AppendLine(Inv, $"{d.GdiName} · {d.MonitorName}{mode}");
            if (!d.Queried)
            {
                sb.AppendLine("  MPO          could not be queried (driver does not answer D3DKMTGetMultiPlaneOverlayCaps)");
                continue;
            }

            sb.AppendLine(Inv, $"  MPO          {(d.MpoSupported ? "supported" : "not offered on this display")}");
            sb.AppendLine(Inv, $"  Planes       {d.MaxPlanes} (of which up to {d.MaxRgbPlanes} take RGB and up to {d.MaxYuvPlanes} take YUV)");
            sb.AppendLine(Inv, $"  Stretch      {d.MaxStretch:0.###}x to {d.MaxShrink:0.###}x");
            sb.AppendLine(Inv, $"  Caps         {CapsText(d.Caps)}");
        }

        sb.AppendLine();
        if (values is null)
        {
            sb.AppendLine("MPO registry values could not be read.");
            return sb.ToString();
        }

        sb.AppendLine(Inv, $"MPO setting   {StateText(MpoSettings.Classify(values))}");
        foreach (var value in MpoSettings.All)
        {
            var data = values.TryGetValue(value, out var v) && v is { } x ? x.ToString(Inv) : "absent";
            sb.AppendLine(Inv, $"  {MpoSettings.Name(value),-16} {data,-7} {MpoSettings.KeyPath(value)}");
        }

        if (RestartPending(displays, values))
        {
            sb.AppendLine();
            sb.AppendLine("Restart pending: the registry asks MPO off, but a display still reports overlay planes.");
            sb.AppendLine("Restart Windows (or the graphics driver and DWM) to apply it.");
        }

        return sb.ToString();
    }

    /// <summary>True when the registry asks MPO off but a display still offers planes.</summary>
    /// <param name="displays">Displays.</param>
    /// <param name="values">Registry data.</param>
    /// <returns>True when a restart is needed.</returns>
    public static bool RestartPending(IReadOnlyList<DisplayPlanes> displays, IReadOnlyDictionary<MpoValue, uint?> values) =>
        MpoSettings.AsksMpoOff(values) && displays.Any(d => d.Queried && d.MpoSupported);

    /// <summary>Names a state.</summary>
    /// <param name="state">State.</param>
    /// <returns>Text.</returns>
    public static string StateText(MpoState state) => state switch
    {
        MpoState.Default => "Windows default",
        MpoState.LowFps => "keep overlays at low frame rates (OverlayMinFPS 0)",
        MpoState.Off => "MPO off (DisableOverlays 1, OverlayTestMode 5)",
        _ => "custom (set by hand or another tool)",
    };

    /// <summary>Caps flags as a comma list.</summary>
    /// <param name="caps">Flags.</param>
    /// <returns>Text.</returns>
    public static string CapsText(MpoCaps caps) =>
        caps == MpoCaps.None
            ? "none"
            : string.Join(", ", Enum.GetValues<MpoCaps>().Where(f => f != MpoCaps.None && caps.HasFlag(f)).Select(f => f.ToString()));
}
