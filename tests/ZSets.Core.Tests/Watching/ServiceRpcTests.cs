using ZSets.Core.Policies;
using ZSets.Core.Watching;

namespace ZSets.Core.Tests.Watching;

public sealed class ServiceRpcTests
{
    private sealed class FakeApi : IServiceApi
    {
        public List<string> Profiles { get; } = [];

        public WatchState State { get; set; } = WatchState.Idle;

        public ServiceStatus GetStatus() => new("1.0", State, Profiles, null, [], null, 0, "etw");

        public ServiceStatus SetProfiles(IReadOnlyList<string> profiles)
        {
            if (profiles.Contains("bad"))
            {
                throw new PolicyException("No shipped profile named 'bad'.");
            }

            Profiles.Clear();
            Profiles.AddRange(profiles);
            return GetStatus();
        }

        public ServiceStatus PauseApplying()
        {
            State = WatchState.Paused;
            return GetStatus();
        }

        public ServiceStatus ResumeApplying()
        {
            State = WatchState.Idle;
            return GetStatus();
        }
    }

    private readonly FakeApi _api = new();

    private ServiceStatus Roundtrip(string method, IReadOnlyList<string>? profiles = null) =>
        ServiceRpc.ReadResponse(ServiceRpc.Handle(ServiceRpc.Request(7, method, profiles), _api));

    [Fact]
    public void GetStatus_round_trips()
    {
        var status = Roundtrip("getStatus");

        Assert.Equal(WatchState.Idle, status.State);
        Assert.Equal("etw", status.Detection);
    }

    [Fact]
    public void SetProfiles_passes_the_names()
    {
        var status = Roundtrip("setProfiles", ["cs2-game", "cs2-inverse"]);

        Assert.Equal(["cs2-game", "cs2-inverse"], status.Profiles);
    }

    [Fact]
    public void Pause_and_resume()
    {
        Assert.Equal(WatchState.Paused, Roundtrip("pause").State);
        Assert.Equal(WatchState.Idle, Roundtrip("resume").State);
    }

    [Fact]
    public void Refusals_reach_the_client_as_errors()
    {
        var ex = Assert.Throws<ServiceRpcException>(() => Roundtrip("setProfiles", ["bad"]));
        Assert.Contains("bad", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Responses_are_json_rpc_2_with_the_request_id()
    {
        var line = ServiceRpc.Handle("""{"jsonrpc":"2.0","id":3,"method":"getStatus"}""", _api);

        Assert.StartsWith("""{"jsonrpc":"2.0","id":3,"result":""", line, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', line);
    }

    [Theory]
    [InlineData("not json", ServiceRpc.InvalidRequest)]
    [InlineData("""{"jsonrpc":"1.0","id":1,"method":"getStatus"}""", ServiceRpc.InvalidRequest)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"format"}""", ServiceRpc.MethodNotFound)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"setProfiles"}""", ServiceRpc.InvalidParams)]
    public void Bad_requests_get_error_codes(string request, int code)
    {
        var line = ServiceRpc.Handle(request, _api);

        Assert.Contains($"\"code\":{code}", line, StringComparison.Ordinal);
        Assert.Throws<ServiceRpcException>(() => ServiceRpc.ReadResponse(line));
    }

    [Fact]
    public void Empty_answer_is_an_error()
    {
        Assert.Throws<ServiceRpcException>(() => ServiceRpc.ReadResponse(null));
    }

    [Fact]
    public void Config_round_trips_and_rejects_unknown_members()
    {
        var config = new ServiceConfig { Profiles = ["cs2-game"], Paused = true };

        var back = ServiceConfigJson.Deserialize(ServiceConfigJson.Serialize(config));

        Assert.Equal(["cs2-game"], back.Profiles);
        Assert.True(back.Paused);
        Assert.Throws<PolicyException>(() => ServiceConfigJson.Deserialize("""{"schemaVersion":1,"profile":["x"]}"""));
        Assert.Throws<PolicyException>(() => ServiceConfigJson.Deserialize("""{"schemaVersion":2}"""));
    }
}
