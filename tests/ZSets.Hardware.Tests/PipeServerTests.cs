using System.IO.Pipes;
using System.Text;
using ZSets.Core.ProcessSets;
using ZSets.Core.Watching;
using ZSets.Service;

namespace ZSets.Hardware.Tests;

/// <summary>Runs the service's pipe server with its real ACL and talks to it like zsets.exe does.</summary>
public sealed class PipeServerTests
{
    private sealed class Api : IServiceApi
    {
        private readonly List<string> _profiles = [];

        public ServiceStatus GetStatus() => new("test", WatchState.Idle, [.. _profiles], null, [], null, 0, "etw");

        public ServiceStatus SetProfiles(IReadOnlyList<string> profiles)
        {
            _profiles.Clear();
            _profiles.AddRange(profiles);
            return GetStatus();
        }

        public ServiceStatus PauseApplying() => GetStatus() with { State = WatchState.Paused };

        public ServiceStatus ResumeApplying() => GetStatus();

        public ServiceStatus SetProcessSet(ProcessSetRule rule) => GetStatus();

        public ServiceStatus RemoveProcessSet(string app) => GetStatus();

        public ServiceStatus EnableProcessSet(string app, bool enabled) => GetStatus();

        public ServiceStatus PlanProcessSet(ProcessSetRule rule) => GetStatus();

        public ServiceStatus SavePowerPlan(ZSets.Core.Power.PowerPlan plan) => GetStatus();

        public ServiceStatus DeletePowerPlan(string name) => GetStatus();

        public ServiceStatus InstallPowerPlan(string name, bool force) => GetStatus();

        public ServiceStatus UninstallPowerPlan(string name) => GetStatus();

        public ServiceStatus ImportPowerPlan(byte[] data, string? name, bool installWhole) => GetStatus();
    }

    [Fact]
    public async Task A_local_client_gets_answers_over_the_pipe()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var name = "zSets-Test-" + Environment.ProcessId;
        using var server = new PipeServer(new Api()) { PipeName = name };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await server.StartAsync(cts.Token);
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut);
            await pipe.ConnectAsync(TimeSpan.FromSeconds(5), cts.Token);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
            using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);

            await writer.WriteLineAsync(ServiceRpc.Request(1, "setProfiles", ["cs2-game"]));
            var set = ServiceRpc.ReadResponse(await reader.ReadLineAsync(cts.Token));
            await writer.WriteLineAsync(ServiceRpc.Request(2, "pause"));
            var paused = ServiceRpc.ReadResponse(await reader.ReadLineAsync(cts.Token));

            Assert.Equal(["cs2-game"], set.Profiles);
            Assert.Equal(WatchState.Paused, paused.State);
        }
        finally
        {
            await server.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public void The_pipe_acl_denies_network_clients_and_allows_interactive_users()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var sddl = PipeServer.CreateSecurity().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);

        Assert.Contains(";;;NU)", sddl, StringComparison.Ordinal); // NETWORK, denied
        Assert.Contains(";;;IU)", sddl, StringComparison.Ordinal); // INTERACTIVE
        Assert.DoesNotContain(";;;WD)", sddl, StringComparison.Ordinal); // never Everyone
        Assert.StartsWith("D:P", sddl, StringComparison.Ordinal); // protected: nothing inherited
    }
}
