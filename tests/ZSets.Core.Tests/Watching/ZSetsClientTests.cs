using System.IO.Pipes;
using ZSets.Client;
using ZSets.Core.Policies;
using ZSets.Core.Tests.Policies;
using ZSets.Core.Watching;

namespace ZSets.Core.Tests.Watching;

public sealed class ZSetsClientTests : IAsyncDisposable
{
    private readonly string _pipe = "zsets-client-" + Guid.NewGuid().ToString("N");
    private readonly FakeServiceV2 _api = new();
    private readonly CancellationTokenSource _cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private Task? _server;

    private void Serve(bool v1Only = false)
    {
        IServiceApi api = v1Only ? new V1Only(_api) : _api;
        _cts.CancelAfter(TimeSpan.FromSeconds(30));
        _server = Task.Run(
            async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    var pipe = new NamedPipeServerStream(_pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    try
                    {
                        await pipe.WaitForConnectionAsync(_cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        await pipe.DisposeAsync();
                        return;
                    }

                    _ = Task.Run(
                        async () =>
                        {
                            await ServiceRpcSession.ServeAsync(pipe, api, () => "tester", _cts.Token);
                            await pipe.DisposeAsync();
                        },
                        _cts.Token);
                }
            },
            _cts.Token);
    }

    private ZSetsClient Client() => new(ZSetsClient.Pipe(_pipe, TimeSpan.FromSeconds(5)));

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        if (_server is { } server)
        {
            await server;
        }

        _cts.Dispose();
    }

    [Fact]
    public async Task Typed_calls_reach_the_service()
    {
        Serve();
        await using var client = Client();
        var ct = _cts.Token;
        var profile = PolicyFixtures.Profile(PolicyKind.Game);
        profile.Name = "mine";

        var saved = await client.SaveProfileAsync(profile, ct);
        var enabled = await client.SetProfilesAsync(["mine"], ct);
        var listed = await client.ListProfilesAsync(ct);

        Assert.Equal("mine", Assert.Single(saved).Name);
        Assert.Equal(["mine"], enabled.Profiles);
        Assert.True(Assert.Single(listed).Enabled);
        Assert.Equal("tester", _api.LastCaller);
        Assert.Equal(3, (await client.PlanProfileAsync(profile, ct)).Processes);
        Assert.NotEmpty((await client.GetTopologyAsync(ct)).CpuSets);
        Assert.Equal(WatchState.Paused, (await client.PauseAsync(ct)).State);
        Assert.Equal(WatchState.Paused, client.Status!.State);
    }

    [Fact]
    public async Task Refusals_and_a_missing_service_are_rpc_exceptions()
    {
        await using var client = Client();

        await Assert.ThrowsAsync<ServiceRpcException>(() => new ZSetsClient(ZSetsClient.Pipe(_pipe, TimeSpan.FromMilliseconds(200))).GetStatusAsync(_cts.Token));
        Serve();
        var ex = await Assert.ThrowsAsync<ServiceRpcException>(() => client.GetProfileAsync("nope", _cts.Token));
        Assert.Equal(ServiceRpc.Refused, ex.Code);
    }

    [Fact]
    public async Task Events_arrive_after_subscribing()
    {
        Serve();
        await using var client = Client();
        var connected = new TaskCompletionSource();
        var paused = new TaskCompletionSource<EventNotification>();
        client.EventReceived += (_, n) =>
        {
            if (n.Event.Kind == "connected")
            {
                connected.TrySetResult();
            }
            else if (n.Event.Kind == ServiceEventKinds.Paused)
            {
                paused.TrySetResult(n);
            }
        };

        client.Start();
        await connected.Task.WaitAsync(_cts.Token);
        Assert.Equal(ConnectionState.Connected, client.State);
        Assert.Equal(2, client.Hello!.Protocol);

        _api.PauseApplying();
        var n = await paused.Task.WaitAsync(_cts.Token);

        Assert.Equal(WatchState.Paused, n.Status.State);
        Assert.Equal(WatchState.Paused, client.Status!.State);
    }

    [Fact]
    public async Task The_event_loop_survives_odd_connect_failures_and_throwing_handlers()
    {
        Serve();
        var real = ZSetsClient.Pipe(_pipe, TimeSpan.FromSeconds(5));
        var calls = 0;
        await using var client = new ZSetsClient(ct => ++calls == 2 ? throw new TimeoutException("all pipe instances busy") : real(ct));
        var connected = new TaskCompletionSource();
        client.ConnectionChanged += (_, _) => throw new InvalidOperationException("handler bug");
        client.EventReceived += (_, n) =>
        {
            if (n.Event.Kind == "connected")
            {
                connected.TrySetResult();
            }
        };

        client.Start();
        await connected.Task.WaitAsync(_cts.Token);

        Assert.Equal(ConnectionState.Connected, client.State);
    }

    [Fact]
    public async Task A_v1_service_is_reported_as_v1_and_polled_instead_of_unreachable()
    {
        Serve(v1Only: true);
        await using var client = Client();
        var connected = new TaskCompletionSource<EventNotification>();
        client.EventReceived += (_, n) => connected.TrySetResult(n);

        client.Start();
        var first = await connected.Task.WaitAsync(_cts.Token);

        Assert.Equal(1, client.Hello!.Protocol);
        Assert.Equal(ConnectionState.Connected, client.State);
        Assert.Equal("9.9", first.Status.Version);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 5)]
    [InlineData(3, 10)]
    [InlineData(40, 10)]
    public void Backoff_is_1_2_5_then_10_seconds(int attempt, int seconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(seconds), ZSetsClient.Backoff(attempt));
    }
}

/// <summary>A service that speaks only protocol v1.</summary>
internal sealed class V1Only(IServiceApi api) : IServiceApi
{
    public ServiceStatus GetStatus() => api.GetStatus();

    public ServiceStatus SetProfiles(IReadOnlyList<string> profiles) => api.SetProfiles(profiles);

    public ServiceStatus PauseApplying() => api.PauseApplying();

    public ServiceStatus ResumeApplying() => api.ResumeApplying();

    public ServiceStatus SetProcessSet(Core.ProcessSets.ProcessSetRule rule) => api.SetProcessSet(rule);

    public ServiceStatus RemoveProcessSet(string app) => api.RemoveProcessSet(app);

    public ServiceStatus EnableProcessSet(string app, bool enabled) => api.EnableProcessSet(app, enabled);

    public ServiceStatus PlanProcessSet(Core.ProcessSets.ProcessSetRule rule) => api.PlanProcessSet(rule);

    public ServiceStatus SavePowerPlan(Core.Power.PowerPlan plan) => api.SavePowerPlan(plan);

    public ServiceStatus DeletePowerPlan(string name) => api.DeletePowerPlan(name);

    public ServiceStatus InstallPowerPlan(string name, bool force) => api.InstallPowerPlan(name, force);

    public ServiceStatus UninstallPowerPlan(string name) => api.UninstallPowerPlan(name);

    public ServiceStatus ImportPowerPlan(byte[] data, string? name, bool installWhole) => api.ImportPowerPlan(data, name, installWhole);
}
