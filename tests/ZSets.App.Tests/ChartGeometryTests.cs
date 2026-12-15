using ZSets.App.ViewModels;

namespace ZSets.App.Tests;

public sealed class ChartGeometryTests
{
    [Fact]
    public void A_full_window_spans_the_width_and_maps_load_to_height()
    {
        var points = ChartGeometry.Points([0, 50, 100], 3, 200, 100);

        Assert.Equal([(0.0, 100.0), (100.0, 50.0), (200.0, 0.0)], points);
    }

    [Fact]
    public void A_short_history_is_drawn_against_the_right_edge()
    {
        var points = ChartGeometry.Points([10, 20], 5, 400, 100);

        Assert.Equal(300, points[0].X);
        Assert.Equal(400, points[1].X);
    }

    [Fact]
    public void Nothing_to_draw_without_size_or_values()
    {
        Assert.Empty(ChartGeometry.Points([], 60, 100, 100));
        Assert.Empty(ChartGeometry.Points([1], 60, 0, 100));
    }

    [Fact]
    public void Values_are_clamped_to_0_100()
    {
        var points = ChartGeometry.Points([-5, 150], 2, 10, 100);

        Assert.Equal(100, points[0].Y);
        Assert.Equal(0, points[1].Y);
    }

    [Theory]
    [InlineData(ChartWindow.Minute, 60)]
    [InlineData(ChartWindow.TenMinutes, 600)]
    [InlineData(ChartWindow.Session, AppState.HistoryLength)]
    public void Each_window_has_its_capacity(ChartWindow window, int samples) => Assert.Equal(samples, ChartGeometry.Capacity(window));
}
