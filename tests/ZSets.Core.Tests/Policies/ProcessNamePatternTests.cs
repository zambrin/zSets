using ZSets.Core.Policies;

namespace ZSets.Core.Tests.Policies;

public sealed class ProcessNamePatternTests
{
    [Theory]
    [InlineData("cs2.exe", "cs2.exe", true)]
    [InlineData("cs2.exe", "CS2", true)]
    [InlineData("cs2", "cs2.exe", true)]
    [InlineData("cs2", "cs2x.exe", false)]
    [InlineData("Razer*", "RazerCentralService.exe", true)]
    [InlineData("*anticheat*", "EAAntiCheat.GameService.exe", true)]
    [InlineData("a*b*c", "aXbYc", true)]
    [InlineData("a*b*c", "aXbY", false)]
    [InlineData("*", "anything.exe", true)]
    public void Matches(string pattern, string name, bool expected) =>
        Assert.Equal(expected, ProcessNamePattern.Matches(pattern, name));
}
