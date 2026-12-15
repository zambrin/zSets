using ZSets.App.ViewModels;

namespace ZSets.App.Tests;

public sealed class ProcessorLoadTests
{
    [Theory]
    [InlineData("0,0", 0, 0)]
    [InlineData("0,27", 0, 27)]
    [InlineData("1,3", 1, 3)]
    public void Pdh_instance_names_map_to_group_and_number(string instance, int group, int number)
    {
        Assert.True(ProcessorLoad.TryParseInstance(instance, out var processor));
        Assert.Equal(new((ushort)group, (byte)number), processor);
    }

    [Theory]
    [InlineData("_Total")]
    [InlineData("0,_Total")]
    [InlineData("")]
    [InlineData("0,300")]
    [InlineData("x,1")]
    public void Totals_and_junk_are_skipped(string instance) => Assert.False(ProcessorLoad.TryParseInstance(instance, out _));
}
