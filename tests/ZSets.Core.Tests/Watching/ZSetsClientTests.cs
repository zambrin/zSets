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

    private void Serve()
    {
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
                            await ServiceRpcSession.ServeAsync(pipe, _api, "tester", _cts.Token);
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
