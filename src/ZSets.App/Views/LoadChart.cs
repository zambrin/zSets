using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace ZSets.App.Views;

/// <summary>
/// The CPU usage line: a <see cref="Polyline"/> until the WinUI <c>Chart</c> control reaches the stable channel
/// (ui-design.md "Preview controls").
/// </summary>
public sealed partial class LoadChart : Grid
{
    private readonly Polyline _line = new() { StrokeThickness = 2, StrokeLineJoin = Microsoft.UI.Xaml.Media.PenLineJoin.Round };
    private IReadOnlyList<double> _values = [];
    private int _capacity = 60;

    /// <summary>Creates the chart.</summary>
    public LoadChart()
    {
        _line.Stroke = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        Children.Add(_line);
        SizeChanged += (_, _) => Draw();
    }

    /// <summary>Shows values (0 to 100, oldest first) across a window of <paramref name="capacity"/> samples.</summary>
    /// <param name="values">The values.</param>
    /// <param name="capacity">Samples across the full width.</param>
    public void Show(IReadOnlyList<double> values, int capacity)
    {
        _values = values;
        _capacity = Math.Max(2, capacity);
        Draw();
    }

    private void Draw()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        _line.Points.Clear();
        if (width <= 0 || height <= 0 || _values.Count == 0)
        {
            return;
        }

        var step = width / (_capacity - 1);
        var start = width - ((_values.Count - 1) * step);
        for (var i = 0; i < _values.Count; i++)
        {
            _line.Points.Add(new Point(start + (i * step), height - (Math.Clamp(_values[i], 0, 100) / 100 * height)));
        }
    }
}
