using System.ComponentModel;
using System.Diagnostics;
using ZSets.App.ViewModels;

namespace ZSets.App.Tests;

public sealed class ServiceInstallerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("zsets-inst-").FullName;
    private readonly List<ProcessStartInfo> _started = [];

    public void Dispose() => Directory.Delete(_folder, true);

    private string Exe()
    {
        var exe = Path.Combine(_folder, "zsets.exe");
        File.WriteAllText(exe, "");
        return exe;
    }

    private ElevatedServiceInstaller Installer(string exe, Func<int>? run = null) =>
        new(exe, (info, _) =>
        {
            _started.Add(info);
            return Task.FromResult(run?.Invoke() ?? 0);
        });

    [Fact]
    public async Task Runs_zsets_elevated_with_the_install_command()
    {
        var exe = Exe();

        var result = await Installer(exe).InstallAsync(["cs2-game-power"], TestContext.Current.CancellationToken);

        Assert.Equal(ServiceInstallOutcome.Done, result.Outcome);
        var info = Assert.Single(_started);
        Assert.Equal(exe, info.FileName);
        Assert.Equal("runas", info.Verb);
        Assert.True(info.UseShellExecute);
        Assert.Equal("service install cs2-game-power", info.Arguments);
    }

    [Fact]
    public async Task Without_profiles_it_reinstalls_and_keeps_the_config()
    {
        await Installer(Exe()).InstallAsync([], TestContext.Current.CancellationToken);

        Assert.Equal("service install", Assert.Single(_started).Arguments);
    }

    [Fact]
    public async Task A_missing_exe_is_not_found()
    {
        var result = await Installer(Path.Combine(_folder, "missing.exe")).InstallAsync([], TestContext.Current.CancellationToken);

        Assert.Equal(ServiceInstallOutcome.NotFound, result.Outcome);
        Assert.Empty(_started);
    }

    [Fact]
    public async Task A_declined_UAC_prompt_is_cancelled()
    {
        var result = await Installer(Exe(), () => throw new Win32Exception(1223)).InstallAsync([], TestContext.Current.CancellationToken);

        Assert.Equal(ServiceInstallOutcome.Cancelled, result.Outcome);
    }

    [Fact]
    public async Task A_failing_exit_code_is_failed()
    {
        var result = await Installer(Exe(), () => 3).InstallAsync([], TestContext.Current.CancellationToken);

        Assert.Equal(ServiceInstallOutcome.Failed, result.Outcome);
        Assert.Equal("zsets.exe exited with code 3", result.Message);
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("x\" & calc")]
    [InlineData("")]
    public async Task Profile_names_that_are_not_plain_are_refused(string name)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Installer(Exe()).InstallAsync([name], TestContext.Current.CancellationToken));
        Assert.Empty(_started);
    }

    [Fact]
    public async Task Any_other_start_failure_is_failed_not_thrown()
    {
        var result = await Installer(Exe(), () => throw new InvalidOperationException("no shell")).InstallAsync([], TestContext.Current.CancellationToken);

        Assert.Equal(ServiceInstallOutcome.Failed, result.Outcome);
        Assert.Equal("no shell", result.Message);
    }
}
