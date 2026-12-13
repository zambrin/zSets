using ZSets.Core.Display;

namespace ZSets.Core.Tests.Display;

public sealed class PresentPathTests
{
    private const string Header = "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,FrameType,CPUStartTime,MsBetweenAppStart";

    private static string Row(string app, int pid, string mode) => $"{app},{pid},0x1,DXGI,0,512,1,{mode},Application,1.0,2.0";

    [Fact]
    public void Counts_frames_per_mode_most_first()
    {
        var csv = string.Join('\n', [Header, .. Enumerable.Repeat(Row("cs2.exe", 10, "Hardware Composed: Independent Flip"), 9), Row("cs2.exe", 10, "Composed: Flip")]);

        var summary = PresentPath.Summarize(new StringReader(csv));

        Assert.Equal(10, summary.TotalFrames);
        Assert.Equal(["cs2.exe"], summary.Applications);
        Assert.Equal(PresentMode.HardwareComposedIndependentFlip, summary.Main!.Mode);
        Assert.Equal(0.9, summary.Main.Share, 3);
        Assert.Equal(PresentMode.ComposedFlip, summary.Modes[1].Mode);
    }

    [Fact]
    public void Filters_by_process_id()
    {
        var csv = string.Join('\n', Header, Row("cs2.exe", 10, "Hardware: Independent Flip"), Row("dwm.exe", 20, "Composed: Flip"));

        var summary = PresentPath.Summarize(new StringReader(csv), processId: 10);

        Assert.Equal(1, summary.TotalFrames);
        Assert.Equal(PresentMode.HardwareIndependentFlip, summary.Main!.Mode);
    }

    [Fact]
    public void Finds_the_column_by_name_in_any_order()
    {
        var csv = "PresentMode,Application\nComposed: Copy with GPU GDI,old.exe\n";

        var summary = PresentPath.Summarize(new StringReader(csv));

        Assert.Equal(PresentQuality.Copied, PresentPath.Quality(summary.Main!.Mode));
    }

    [Fact]
    public void Csv_without_present_mode_is_rejected()
    {
        Assert.Throws<FormatException>(() => PresentPath.Summarize(new StringReader("Application,ProcessID\na,1\n")));
    }

    [Fact]
    public void Empty_capture_has_no_main_mode()
    {
        Assert.Null(PresentPath.Summarize(new StringReader(Header + "\n")).Main);
    }

    [Theory]
    [InlineData("Hardware: Independent Flip", PresentQuality.Direct)]
    [InlineData("Hardware Composed: Independent Flip", PresentQuality.Direct)]
    [InlineData("Hardware: Legacy Flip", PresentQuality.Direct)]
    [InlineData("Composed: Flip", PresentQuality.Composed)]
    [InlineData("Composed: Copy with CPU GDI", PresentQuality.Copied)]
    [InlineData("Something new", PresentQuality.Unknown)]
    public void Modes_map_to_quality(string name, PresentQuality expected)
    {
        Assert.Equal(expected, PresentPath.Quality(PresentPath.Parse(name)));
    }

    [Fact]
    public void Composed_games_get_causes_and_direct_ones_none()
    {
        Assert.Empty(PresentPath.Causes(PresentMode.HardwareIndependentFlip, mpoAskedOff: false));
        Assert.Contains(PresentPath.Causes(PresentMode.ComposedFlip, mpoAskedOff: true), c => c.Contains("MPO is turned off", StringComparison.Ordinal));
        Assert.Contains(PresentPath.Causes(PresentMode.ComposedCopyGpuGdi, mpoAskedOff: false), c => c.Contains("BitBlt", StringComparison.Ordinal));
    }
}
