using System.Globalization;

namespace ZSets.Core.Display;

/// <summary>How a frame reached the display, as PresentMon's <c>PresentMode</c> column names it.</summary>
public enum PresentMode
{
    /// <summary><c>Hardware: Independent Flip</c>: DirectFlip on the primary plane.</summary>
    HardwareIndependentFlip,

    /// <summary><c>Hardware Composed: Independent Flip</c>: DirectFlip on an MPO plane.</summary>
    HardwareComposedIndependentFlip,

    /// <summary><c>Hardware: Legacy Flip</c>: classic exclusive fullscreen.</summary>
    HardwareLegacyFlip,

    /// <summary><c>Hardware: Legacy Copy to front buffer</c>: old exclusive fullscreen with a copy.</summary>
    HardwareLegacyCopy,

    /// <summary><c>Composed: Flip</c>: flip model, composed by DWM.</summary>
    ComposedFlip,

    /// <summary><c>Composed: Composition Atlas</c>.</summary>
    ComposedCompositionAtlas,

    /// <summary><c>Composed: Copy with GPU GDI</c>.</summary>
    ComposedCopyGpuGdi,

    /// <summary><c>Composed: Copy with CPU GDI</c>.</summary>
    ComposedCopyCpuGdi,

    /// <summary>Anything else (<c>Unknown</c>, <c>Other</c>, a name a newer PresentMon added).</summary>
    Unknown,
}

/// <summary>How good a present mode is for latency.</summary>
public enum PresentQuality
{
    /// <summary>The game's frame is scanned out directly.</summary>
    Direct,

    /// <summary>DWM composes the frame (about one frame later).</summary>
    Composed,

    /// <summary>The frame is copied, then composed.</summary>
    Copied,

    /// <summary>Not known.</summary>
    Unknown,
}

/// <summary>Share of frames in one present mode.</summary>
/// <param name="Mode">The mode.</param>
/// <param name="Name">The name as PresentMon wrote it.</param>
/// <param name="Frames">Frames in this mode.</param>
/// <param name="Share">Fraction of all frames, 0 to 1.</param>
public sealed record PresentModeShare(PresentMode Mode, string Name, int Frames, double Share);

/// <summary>What a PresentMon capture says about one game.</summary>
/// <param name="TotalFrames">Frames counted.</param>
/// <param name="Applications">Process names seen in the capture.</param>
/// <param name="Modes">Modes, most frames first.</param>
public sealed record PresentSummary(int TotalFrames, IReadOnlyList<string> Applications, IReadOnlyList<PresentModeShare> Modes)
{
    /// <summary>The mode most frames used, or null for an empty capture.</summary>
    public PresentModeShare? Main => Modes.Count > 0 ? Modes[0] : null;
}

/// <summary>Reads PresentMon CSV output and names the result (ADR-0018).</summary>
public static class PresentPath
{
    /// <summary>Maps a PresentMon mode name.</summary>
    /// <param name="name">Text from the <c>PresentMode</c> column.</param>
    /// <returns>The mode.</returns>
    public static PresentMode Parse(string name) => name?.Trim() switch
    {
        "Hardware: Independent Flip" => PresentMode.HardwareIndependentFlip,
        "Hardware Composed: Independent Flip" => PresentMode.HardwareComposedIndependentFlip,
        "Hardware: Legacy Flip" => PresentMode.HardwareLegacyFlip,
        "Hardware: Legacy Copy to front buffer" => PresentMode.HardwareLegacyCopy,
        "Composed: Flip" => PresentMode.ComposedFlip,
        "Composed: Composition Atlas" => PresentMode.ComposedCompositionAtlas,
        "Composed: Copy with GPU GDI" => PresentMode.ComposedCopyGpuGdi,
        "Composed: Copy with CPU GDI" => PresentMode.ComposedCopyCpuGdi,
        _ => PresentMode.Unknown,
    };

    /// <summary>How good a mode is.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>Quality.</returns>
    public static PresentQuality Quality(PresentMode mode) => mode switch
    {
        PresentMode.HardwareIndependentFlip or PresentMode.HardwareComposedIndependentFlip
            or PresentMode.HardwareLegacyFlip or PresentMode.HardwareLegacyCopy => PresentQuality.Direct,
        PresentMode.ComposedFlip or PresentMode.ComposedCompositionAtlas => PresentQuality.Composed,
        PresentMode.ComposedCopyGpuGdi or PresentMode.ComposedCopyCpuGdi => PresentQuality.Copied,
        _ => PresentQuality.Unknown,
    };

    /// <summary>
    /// Counts frames per present mode in a PresentMon CSV (1.x or 2.x columns). Rows are read by header name, so
    /// column order does not matter. Rows for other processes are skipped when <paramref name="processId"/> is given.
    /// </summary>
    /// <param name="csv">The CSV text.</param>
    /// <param name="processId">Only count this process, or null for all rows.</param>
    /// <returns>The summary.</returns>
    /// <exception cref="FormatException">There is no <c>PresentMode</c> column.</exception>
    public static PresentSummary Summarize(TextReader csv, int? processId = null)
    {
        ArgumentNullException.ThrowIfNull(csv);
        var header = csv.ReadLine() ?? throw new FormatException("The PresentMon CSV is empty.");
        var columns = Split(header);
        var mode = columns.IndexOf("PresentMode");
        if (mode < 0)
        {
            throw new FormatException("The CSV has no PresentMode column. Was it written by PresentMon?");
        }

        var app = columns.IndexOf("Application");
        var pid = columns.IndexOf("ProcessID");
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var apps = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = 0;
        while (csv.ReadLine() is { } line)
        {
            if (line.Length == 0)
            {
                continue;
            }

            var cells = Split(line);
            if (cells.Count <= mode)
            {
                continue;
            }

            if (processId is { } wanted && pid >= 0 && pid < cells.Count
                && int.TryParse(cells[pid], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rowPid) && rowPid != wanted)
            {
                continue;
            }

            if (app >= 0 && app < cells.Count && cells[app].Length > 0)
            {
                apps.Add(cells[app]);
            }

            counts[cells[mode]] = counts.GetValueOrDefault(cells[mode]) + 1;
            total++;
        }

        var modes = counts
            .OrderByDescending(c => c.Value)
            .ThenBy(c => c.Key, StringComparer.Ordinal)
            .Select(c => new PresentModeShare(Parse(c.Key), c.Key, c.Value, (double)c.Value / total))
            .ToList();
        return new(total, apps.ToList(), modes);
    }

    /// <summary>A one-line verdict in plain words, as the app shows it.</summary>
    /// <param name="mode">The main mode.</param>
    /// <returns>Headline.</returns>
    public static string Headline(PresentMode mode) => mode switch
    {
        PresentMode.HardwareComposedIndependentFlip => "Straight to the screen, on its own plane",
        PresentMode.HardwareIndependentFlip => "Straight to the screen",
        PresentMode.HardwareLegacyFlip or PresentMode.HardwareLegacyCopy => "Straight to the screen, old fullscreen mode",
        PresentMode.ComposedFlip or PresentMode.ComposedCompositionAtlas => "Windows redraws each frame before it shows",
        PresentMode.ComposedCopyGpuGdi or PresentMode.ComposedCopyCpuGdi => "Windows copies and redraws each frame",
        _ => "Not known",
    };

    /// <summary>Likely causes when a game is composed or copied, most likely first.</summary>
    /// <param name="mode">The main mode.</param>
    /// <param name="mpoAskedOff">True when the registry asks MPO off.</param>
    /// <returns>Causes; empty for direct modes.</returns>
    public static IReadOnlyList<string> Causes(PresentMode mode, bool mpoAskedOff)
    {
        var quality = Quality(mode);
        if (quality is PresentQuality.Direct or PresentQuality.Unknown)
        {
            return [];
        }

        var causes = new List<string>();
        if (quality == PresentQuality.Copied)
        {
            causes.Add("The game uses the old BitBlt model: turn on \"Optimizations for windowed games\" (Settings > Display > Graphics), or use exclusive fullscreen.");
        }

        causes.Add("An overlay is hooked into the game (Discord in-game overlay, recording or chat tools), even when hidden.");
        causes.Add("The game window does not cover the whole display (windowed mode, or a resolution that needs scaling).");
        causes.Add("GPU or display scaling, HDR, or 10-bit output in SDR.");
        if (mpoAskedOff)
        {
            causes.Add("MPO is turned off in the registry, so a scaled or partial window cannot get an overlay plane (zsets mpo default).");
        }

        return causes;
    }

    private static List<string> Split(string line) =>
        line.Split(',').Select(c => c.Trim().Trim('"')).ToList();
}
