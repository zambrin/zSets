namespace ZSets.App.ViewModels;

/// <summary>Where the CPU usage line's points go (the app draws them with a <c>Polyline</c>).</summary>
public static class ChartGeometry
{
    /// <summary>Samples across the full width for a window.</summary>
    /// <param name="window">The window.</param>
    /// <returns>Samples, one a second.</returns>
    public static int Capacity(ChartWindow window) => window switch
    {
        ChartWindow.Minute => 60,
        ChartWindow.TenMinutes => 600,
        _ => AppState.HistoryLength,
    };

    /// <summary>
    /// Points for <paramref name="values"/> (0 to 100, oldest first) on a <paramref name="width"/> by
    /// <paramref name="height"/> area: <paramref name="capacity"/> samples span the width, the newest sits at the right
    /// edge, 100 % at the top.
    /// </summary>
    /// <param name="values">The values.</param>
    /// <param name="capacity">Samples across the full width.</param>
    /// <param name="width">Area width.</param>
    /// <param name="height">Area height.</param>
    /// <returns>The points, empty when there is nothing to draw.</returns>
    public static IReadOnlyList<(double X, double Y)> Points(IReadOnlyList<double> values, int capacity, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (width <= 0 || height <= 0 || values.Count == 0)
        {
            return [];
        }

        var shown = values.Count > capacity ? values.Skip(values.Count - capacity).ToList() : values;
        var step = width / (Math.Max(2, capacity) - 1);
        var start = width - ((shown.Count - 1) * step);
        return [.. shown.Select((v, i) => (start + (i * step), height - (Math.Clamp(v, 0, 100) / 100 * height)))];
    }
}
