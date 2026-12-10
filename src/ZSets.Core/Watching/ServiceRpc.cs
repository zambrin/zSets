using System.Text.Json;
using System.Text.Json.Serialization;
using ZSets.Core.Policies;

namespace ZSets.Core.Watching;

/// <summary>One game process, as the service reports it.</summary>
/// <param name="Id">Process ID.</param>
/// <param name="Name">Image name.</param>
/// <param name="SessionId">Windows session.</param>
public sealed record ServiceProcess(int Id, string Name, int SessionId);

/// <summary>What <c>getStatus</c> (and every other method) returns.</summary>
/// <param name="Version">Version of the service.</param>
/// <param name="State">Idle, Active or Paused.</param>
/// <param name="Profiles">Enabled profiles, in priority order.</param>
/// <param name="ActiveProfile">The applied profile, or null.</param>
/// <param name="GameProcesses">Its game processes.</param>
/// <param name="ActiveSinceUtc">When it was applied.</param>
/// <param name="JournalEntries">Changes recorded in the journal.</param>
/// <param name="Detection"><c>etw</c>, or <c>polling</c> when the ETW session could not start.</param>
public sealed record ServiceStatus(
    string Version,
    WatchState State,
    IReadOnlyList<string> Profiles,
    string? ActiveProfile,
    IReadOnlyList<ServiceProcess> GameProcesses,
    DateTimeOffset? ActiveSinceUtc,
    int JournalEntries,
    string Detection);

/// <summary>What the service offers over its named pipe. Every method returns the status after the call.</summary>
public interface IServiceApi
{
    /// <summary>Reads the status.</summary>
    /// <returns>The status.</returns>
    ServiceStatus GetStatus();

    /// <summary>Replaces the enabled profiles and saves the settings.</summary>
    /// <param name="profiles">Profile names, in priority order.</param>
    /// <returns>The status.</returns>
    /// <exception cref="PolicyException">A name is unknown or a profile does not fit this CPU.</exception>
    ServiceStatus SetProfiles(IReadOnlyList<string> profiles);

    /// <summary>Restores everything now and stops applying until <see cref="ResumeApplying"/>; survives a restart.</summary>
    /// <returns>The status.</returns>
    ServiceStatus PauseApplying();

    /// <summary>Applies automatically again.</summary>
    /// <returns>The status.</returns>
    ServiceStatus ResumeApplying();
}

/// <summary>Thrown by the client side when the service answers with an error or something unreadable.</summary>
public sealed class ServiceRpcException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ServiceRpcException()
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">Message.</param>
    public ServiceRpcException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">Message.</param>
    /// <param name="innerException">Cause.</param>
    public ServiceRpcException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The service's pipe protocol (ADR-0016): JSON-RPC 2.0, one UTF-8 JSON message per line, one request per connection
/// or several in a row. Methods: <c>getStatus</c>, <c>setProfiles</c> (<c>{"profiles":[...]}</c>), <c>pause</c>,
/// <c>resume</c>. The framing matches StreamJsonRpc's newline-delimited handler, so the tray app can use either.
/// </summary>
public static class ServiceRpc
{
    /// <summary>Name of the pipe: <c>\\.\pipe\zSets</c>.</summary>
    public const string PipeName = "zSets";

    /// <summary>JSON-RPC: the method does not exist.</summary>
    public const int MethodNotFound = -32601;

    /// <summary>JSON-RPC: the request is not valid JSON-RPC.</summary>
    public const int InvalidRequest = -32600;

    /// <summary>JSON-RPC: the parameters are wrong.</summary>
    public const int InvalidParams = -32602;

    /// <summary>Application error: the call was refused (unknown profile, profile does not fit the CPU).</summary>
    public const int Refused = -32000;

    /// <summary>Builds a request line (without the newline).</summary>
    /// <param name="id">Request ID.</param>
    /// <param name="method">Method name.</param>
    /// <param name="profiles">Profiles, for <c>setProfiles</c>.</param>
    /// <returns>JSON text.</returns>
    public static string Request(int id, string method, IReadOnlyList<string>? profiles = null) =>
        JsonSerializer.Serialize(
            new RpcRequest { Id = id, Method = method, Params = profiles is null ? null : new RpcParams { Profiles = profiles } },
            ServiceJsonContext.Default.RpcRequest);

    /// <summary>Handles one request line on the service side. Never throws for bad input: errors become responses.</summary>
    /// <param name="line">The request.</param>
    /// <param name="api">The service.</param>
    /// <returns>The response line (without the newline).</returns>
    public static string Handle(string line, IServiceApi api)
    {
        ArgumentNullException.ThrowIfNull(api);
        RpcRequest? request;
        try
        {
            request = JsonSerializer.Deserialize(line, ServiceJsonContext.Default.RpcRequest);
        }
        catch (JsonException ex)
        {
            return Error(null, InvalidRequest, $"Not a JSON-RPC request: {ex.Message}");
        }

        if (request is null || request.Jsonrpc != "2.0" || string.IsNullOrEmpty(request.Method))
        {
            return Error(request?.Id, InvalidRequest, "Not a JSON-RPC 2.0 request.");
        }

        try
        {
            var status = request.Method switch
            {
                "getStatus" => api.GetStatus(),
                "setProfiles" when request.Params?.Profiles is { } names => api.SetProfiles(names),
                "setProfiles" => null,
                "pause" => api.PauseApplying(),
                "resume" => api.ResumeApplying(),
                _ => throw new MissingMethodException(request.Method),
            };
            return status is null
                ? Error(request.Id, InvalidParams, "setProfiles needs {\"profiles\": [...]}.")
                : JsonSerializer.Serialize(new RpcResponse { Id = request.Id, Result = status }, ServiceJsonContext.Default.RpcResponse);
        }
        catch (MissingMethodException)
        {
            return Error(request.Id, MethodNotFound, $"Unknown method {request.Method}.");
        }
        catch (PolicyException ex)
        {
            return Error(request.Id, Refused, ex.Message);
        }
    }

    /// <summary>Reads a response line on the client side.</summary>
    /// <param name="line">The response.</param>
    /// <returns>The status it carries.</returns>
    /// <exception cref="ServiceRpcException">The service refused the call or the answer is unreadable.</exception>
    public static ServiceStatus ReadResponse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new ServiceRpcException("The zSets service closed the connection without an answer.");
        }

        RpcResponse? response;
        try
        {
            response = JsonSerializer.Deserialize(line, ServiceJsonContext.Default.RpcResponse);
        }
        catch (JsonException ex)
        {
            throw new ServiceRpcException($"Unreadable answer from the zSets service: {ex.Message}", ex);
        }

        if (response?.Error is { } error)
        {
            throw new ServiceRpcException(error.Message);
        }

        return response?.Result ?? throw new ServiceRpcException("The zSets service answered without a result.");
    }

    private static string Error(int? id, int code, string message) =>
        JsonSerializer.Serialize(new RpcResponse { Id = id, Error = new RpcError { Code = code, Message = message } }, ServiceJsonContext.Default.RpcResponse);
}

/// <summary>A JSON-RPC 2.0 request.</summary>
internal sealed record RpcRequest
{
    public string Jsonrpc { get; set; } = "2.0";

    public int? Id { get; set; }

    public string Method { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RpcParams? Params { get; set; }
}

/// <summary>Parameters of every method (only <c>setProfiles</c> has any).</summary>
internal sealed record RpcParams
{
    public IReadOnlyList<string>? Profiles { get; set; }
}

/// <summary>A JSON-RPC 2.0 response.</summary>
internal sealed record RpcResponse
{
    public string Jsonrpc { get; set; } = "2.0";

    public int? Id { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ServiceStatus? Result { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RpcError? Error { get; set; }
}

/// <summary>A JSON-RPC 2.0 error.</summary>
internal sealed record RpcError
{
    public int Code { get; set; }

    public string Message { get; set; } = "";
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(RpcRequest))]
[JsonSerializable(typeof(RpcResponse))]
internal sealed partial class ServiceJsonContext : JsonSerializerContext;
