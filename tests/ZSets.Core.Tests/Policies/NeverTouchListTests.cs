using ZSets.Core.Policies;

namespace ZSets.Core.Tests.Policies;

public sealed class NeverTouchListTests
{
    [Theory]
    [InlineData("audiodg.exe", NeverTouchCategory.AudioVideoInput)]
    [InlineData("dwm.exe", NeverTouchCategory.AudioVideoInput)]
    [InlineData("csrss.exe", NeverTouchCategory.WindowsCore)]
    [InlineData("CSRSS", NeverTouchCategory.WindowsCore)]
    [InlineData("svchost.exe", NeverTouchCategory.WindowsCore)]
    [InlineData("WUDFHost.exe", NeverTouchCategory.DriversAndPeripherals)]
    [InlineData("lghub_agent.exe", NeverTouchCategory.DriversAndPeripherals)]
    [InlineData("RazerCentralService.exe", NeverTouchCategory.DriversAndPeripherals)]
    [InlineData("RzEngineMon.exe", NeverTouchCategory.DriversAndPeripherals)]
    [InlineData("FanControl.exe", NeverTouchCategory.DriversAndPeripherals)]
    [InlineData("GameInputSvc.exe", NeverTouchCategory.AudioVideoInput)]
    [InlineData("nvsphelper64.exe", NeverTouchCategory.AudioVideoInput)]
    [InlineData("NVIDIA Overlay.exe", NeverTouchCategory.AudioVideoInput)]
    [InlineData("gameoverlayui64.exe", NeverTouchCategory.AudioVideoInput)]
    [InlineData("steam.exe", NeverTouchCategory.GameClients)]
    [InlineData("steamwebhelper.exe", NeverTouchCategory.GameClients)]
    [InlineData("XboxGameBarWidgets.exe", NeverTouchCategory.AudioVideoInput)]
    [InlineData("GameBar.exe", NeverTouchCategory.AudioVideoInput)]
    [InlineData("EasyAntiCheat_EOS.exe", NeverTouchCategory.AntiCheat)]
    [InlineData("EAAntiCheat.GameServiceLauncher.exe", NeverTouchCategory.AntiCheat)]
    [InlineData("vgc.exe", NeverTouchCategory.AntiCheat)]
    [InlineData("PresentMon-2.6.1-x64.exe", NeverTouchCategory.Measurement)]
    [InlineData("zsets.exe", NeverTouchCategory.Self)]
    public void Protects(string name, NeverTouchCategory category) =>
        Assert.Equal(category, NeverTouchList.Find(name)?.Category);

    [Theory]
    [InlineData("cs2.exe")]
    [InlineData("Discord.exe")]
    [InlineData("chrome.exe")]
    [InlineData("explorer.exe")]
    [InlineData("svchost2.exe")]
    public void Does_not_protect_ordinary_apps(string name) => Assert.Null(NeverTouchList.Find(name));
}
