using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Core.ProcessSets;
using ZSets.Core.Topology;

namespace ZSets.Core.Watching;

/// <summary>One game process, as the service reports it.</summary>
/// <param name="Id">Process ID.</param>
/// <param name="Name">Image name.</param>
/// <param name="SessionId">Windows session.</param>
public sealed record ServiceProcess(int Id, string Name, int SessionId);

/// <summary>One Process Sets rule as the service reports it (ADR-0019).</summary>
/// <param name="Rule">The rule.</param>
/// <param name="Fits">True when its cores exist on this CPU.</param>
/// <param name="Problem">Why it is not applied (disabled, does not fit), or null.</param>
/// <param name="LogicalProcessors">Logical processors of its cores (0 when it does not fit).</param>
/// <param name="CpuSetIds">CPU Set IDs of its cores.</param>
/// <param name="Processes">Processes it owns now.</param>
/// <param name="Warnings">Things to know, such as sharing cores with the running game.</param>
public sealed record ProcessSetRuleStatus(
    ProcessSetRule Rule,
    bool Fits,
    string? Problem,
    int LogicalProcessors,
    IReadOnlyList<uint> CpuSetIds,
    IReadOnlyList<ServiceProcess> Processes,
    IReadOnlyList<string> Warnings);

/// <summary>The Process Sets part of the status.</summary>
/// <param name="Rules">Every rule, in priority order.</param>
/// <param name="JournalEntries">Changes recorded in the Process Sets journal.</param>
public sealed record ProcessSetsStatus(IReadOnlyList<ProcessSetRuleStatus> Rules, int JournalEntries);

/// <summary>One setting of the shared session power plan.</summary>
/// <param name="Setting">Alias or GUID pair.</param>
/// <param name="Value">Value (AC and DC).</param>
/// <param name="Owner">The game or app whose plan set it.</param>
public sealed record PowerSettingStatus(string Setting, uint Value, string Owner);

/// <summary>The shared session power plan (ADR-0020).</summary>
/// <param name="SessionPlan">Name of the zSets copy, or null when none is active.</param>
/// <param name="Owners">Games and apps that want a plan now, highest priority first.</param>
/// <param name="Settings">The merged settings.</param>
/// <param name="Conflicts">Settings two owners want differently, with the winner.</param>
/// <param name="Problem">Why the plan could not be applied, until the owners change.</param>
public sealed record PowerStatus(
    string? SessionPlan, IReadOnlyList<string> Owners, IReadOnlyList<PowerSettingStatus> Settings, IReadOnlyList<string> Conflicts, string? Problem);

/// <summary>A zSets power plan the service knows.</summary>
/// <param name="Plan">The plan.</param>
/// <param name="Shipped">True for plans shipped with zSets (read only).</param>
/// <param name="UsedBy">Enabled profiles and Process Sets rules that name it.</param>
public sealed record PowerPlanStatus(PowerPlan Plan, bool Shipped, IReadOnlyList<string> UsedBy);

/// <summary>A zSets power plan installed into Windows (ADR-0020).</summary>
/// <param name="Name">The zSets plan name (for an imported file, the name the user gave it).</param>
/// <param name="WindowsName">Its name in Windows, <c>zSets · ...</c>.</param>
/// <param name="Scheme">GUID of the Windows plan.</param>
/// <param name="State">Ok, ChangedOutside or Gone.</param>
/// <param name="Imported">True for a <c>.pow</c> file installed whole.</param>
/// <param name="Active">True when it is the active Windows plan.</param>
/// <param name="InstalledAtUtc">When it was installed or last rewritten.</param>
public sealed record InstalledPowerPlanStatus(
    string Name, string WindowsName, Guid Scheme, InstalledPlanState State, bool Imported, bool Active, DateTime InstalledAtUtc);

/// <summary>What <c>getStatus</c> (and every other method) returns.</summary>
/// <param name="Version">Version of the service.</param>
/// <param name="State">Idle, Active or Paused.</param>
/// <param name="Profiles">Enabled profiles, in priority order.</param>
/// <param name="ActiveProfile">The applied profile, or null.</param>
/// <param name="GameProcesses">Its game processes.</param>
/// <param name="ActiveSinceUtc">When it was applied.</param>
/// <param name="JournalEntries">Changes recorded in the journal.</param>
/// <param name="Detection"><c>etw</c>, or <c>polling</c> when the ETW session could not start.</param>
/// <param name="ProcessSets">Process Sets rules and what they own (null from a service older than ADR-0019).</param>
/// <param name="Preview">What a rule would do, filled only by <c>planProcessSet</c>.</param>
/// <param name="Power">The shared session power plan (null from a service older than ADR-0020).</param>
/// <param name="PowerPlans">Every zSets power plan (null from a service older than ADR-0020).</param>
/// <param name="InstalledPowerPlans">zSets plans installed into Windows (null from a service without installs).</param>
/// <param name="Import">What a <c>.pow</c> file holds, filled only by <c>importPowerPlan</c>.</param>
public sealed record ServiceStatus(
    string Version,
    WatchState State,
    IReadOnlyList<string> Profiles,
    string? ActiveProfile,
    IReadOnlyList<ServiceProcess> GameProcesses,
    DateTimeOffset? ActiveSinceUtc,
    int JournalEntries,
    string Detection,
    ProcessSetsStatus? ProcessSets = null,
    ProcessSetRuleStatus? Preview = null,
    PowerStatus? Power = null,
    IReadOnlyList<PowerPlanStatus>? PowerPlans = null,
    IReadOnlyList<InstalledPowerPlanStatus>? InstalledPowerPlans = null,
    PowFileReport? Import = null);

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

    /// <summary>Adds a Process Sets rule, or replaces the rule for the same app, saves it and applies it now.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>The status.</returns>
    /// <exception cref="PolicyException">The rule is invalid, for a never-touch app or for a game of an enabled profile.</exception>
    ServiceStatus SetProcessSet(ProcessSetRule rule);

    /// <summary>Restores the app's processes and deletes its rule.</summary>
    /// <param name="app">The rule's app.</param>
    /// <returns>The status.</returns>
    /// <exception cref="PolicyException">There is no rule for the app.</exception>
    ServiceStatus RemoveProcessSet(string app);

    /// <summary>Turns a rule on or off, keeping it.</summary>
    /// <param name="app">The rule's app.</param>
    /// <param name="enabled">On or off.</param>
    /// <returns>The status.</returns>
    /// <exception cref="PolicyException">There is no rule for the app.</exception>
    ServiceStatus EnableProcessSet(string app, bool enabled);

    /// <summary>Dry run of a rule against the running processes; changes nothing.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>The status with <see cref="ServiceStatus.Preview"/> filled in.</returns>
    /// <exception cref="PolicyException">The rule is invalid.</exception>
    ServiceStatus PlanProcessSet(ProcessSetRule rule);

    /// <summary>Validates and saves a zSets power plan; a plan in use is applied with its new settings.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The status.</returns>
    /// <exception cref="PolicyException">The plan is invalid or has a shipped plan's name.</exception>
    ServiceStatus SavePowerPlan(PowerPlan plan);

    /// <summary>Deletes a saved zSets power plan.</summary>
    /// <param name="name">The plan's name.</param>
    /// <returns>The status.</returns>
    /// <exception cref="PolicyException">The plan is shipped, missing, or named by a profile or rule.</exception>
    ServiceStatus DeletePowerPlan(string name);

    /// <summary>Installs a zSets power plan into Windows as <c>zSets · &lt;name&gt;</c>, or rewrites it in place.</summary>
    /// <param name="name">The plan's name.</param>
    /// <param name="force">Overwrite an installed plan that was changed outside zSets.</param>
    /// <returns>The status.</returns>
    /// <exception cref="PolicyException">No such plan, Windows refused, or the plan was changed outside zSets.</exception>
    ServiceStatus InstallPowerPlan(string name, bool force);

    /// <summary>Removes an installed plan from Windows; Balanced is activated first when it was active.</summary>
    /// <param name="name">The installed plan's name.</param>
    /// <returns>The status.</returns>
    /// <exception cref="PolicyException">Nothing is installed under that name, or Windows refused.</exception>
    ServiceStatus UninstallPowerPlan(string name);

    /// <summary>
    /// Reads a <c>.pow</c> file (its bytes, never a path) and reports what it holds; nothing is kept. With
    /// <paramref name="installWhole"/> the file is installed into Windows as it is instead.
    /// </summary>
    /// <param name="data">The file's bytes.</param>
    /// <param name="name">Name for the plan; the file's own name when null.</param>
    /// <param name="installWhole">Install the whole file as <c>zSets · imported &lt;name&gt;</c>.</param>
    /// <returns>The status with <see cref="ServiceStatus.Import"/> filled in.</returns>
    /// <exception cref="PolicyException">The file is too big or Windows refused it.</exception>
    ServiceStatus ImportPowerPlan(byte[] data, string? name, bool installWhole);
}

/// <summary>Thrown by the client side when the service answers with an error or something unreadable.</summary>
public sealed class ServiceRpcException : Exception
{
    /// <summary>The JSON-RPC error code, or 0 when the failure was not an error answer.</summary>
    public int Code { get; init; }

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
/// <c>resume</c>, and for Process Sets (ADR-0019) <c>setProcessSet</c> and <c>planProcessSet</c> (<c>{"rule":{...}}</c>),
/// <c>removeProcessSet</c> (<c>{"app":"obs64"}</c>), <c>enableProcessSet</c> (<c>{"app":"obs64","enabled":false}</c>),
/// and for zSets power plans (ADR-0020) <c>savePowerPlan</c> (<c>{"plan":{...}}</c>) and <c>deletePowerPlan</c>
/// (<c>{"name":"mine"}</c>), <c>installPowerPlan</c> (<c>{"name":"boost","force":false}</c>), <c>uninstallPowerPlan</c>
/// (<c>{"name":"boost"}</c>) and <c>importPowerPlan</c> (<c>{"data":"base64...","name":"guide","installWhole":false}</c>). The framing matches StreamJsonRpc's newline-delimited handler, so the tray app can use either.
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

    /// <summary>Builds a Process Sets request line (without the newline).</summary>
    /// <param name="id">Request ID.</param>
    /// <param name="method"><c>setProcessSet</c>, <c>planProcessSet</c>, <c>removeProcessSet</c> or <c>enableProcessSet</c>.</param>
    /// <param name="rule">The rule, for set and plan.</param>
    /// <param name="app">The app, for remove and enable.</param>
    /// <param name="enabled">On or off, for enable.</param>
    /// <returns>JSON text.</returns>
    public static string ProcessSetRequest(int id, string method, ProcessSetRule? rule = null, string? app = null, bool? enabled = null) =>
        JsonSerializer.Serialize(
            new RpcRequest { Id = id, Method = method, Params = new RpcParams { Rule = rule, App = app, Enabled = enabled } },
            ServiceJsonContext.Default.RpcRequest);

    /// <summary>Builds a power plan request line (without the newline).</summary>
    /// <param name="id">Request ID.</param>
    /// <param name="method"><c>savePowerPlan</c>, <c>deletePowerPlan</c>, <c>installPowerPlan</c> or <c>uninstallPowerPlan</c>.</param>
    /// <param name="plan">The plan, for save.</param>
    /// <param name="name">The name, for the others.</param>
    /// <returns>JSON text.</returns>
    /// <param name="force">Overwrite changes made outside zSets, for install.</param>
    public static string PowerPlanRequest(int id, string method, PowerPlan? plan = null, string? name = null, bool? force = null) =>
        JsonSerializer.Serialize(
            new RpcRequest { Id = id, Method = method, Params = new RpcParams { Plan = plan, Name = name, Force = force } },
            ServiceJsonContext.Default.RpcRequest);

    /// <summary>Builds an <c>importPowerPlan</c> request line (without the newline).</summary>
    /// <param name="id">Request ID.</param>
    /// <param name="data">The <c>.pow</c> file's bytes.</param>
    /// <param name="name">Name for the plan, or null.</param>
    /// <param name="installWhole">Install the whole file.</param>
    /// <returns>JSON text.</returns>
    public static string ImportRequest(int id, byte[] data, string? name = null, bool installWhole = false) =>
        JsonSerializer.Serialize(
            new RpcRequest { Id = id, Method = "importPowerPlan", Params = new RpcParams { Data = data, Name = name, InstallWhole = installWhole } },
            ServiceJsonContext.Default.RpcRequest);

    /// <summary>Handles one request line on the service side. Never throws for bad input: errors become responses.</summary>
    /// <param name="line">The request.</param>
    /// <param name="api">The service.</param>
    /// <returns>The response line (without the newline).</returns>
    public static string Handle(string line, IServiceApi api) => Handle(line, api, caller: "");

    /// <summary>Handles one request line on the service side. Never throws for bad input: errors become responses.</summary>
    /// <param name="line">The request.</param>
    /// <param name="api">The service; protocol v2 methods need <see cref="IServiceApiV2"/>.</param>
    /// <param name="caller">Account of the client, for the log of profile saves.</param>
    /// <returns>The response line (without the newline).</returns>
    public static string Handle(string line, IServiceApi api, string caller)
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
            var p = request.Params;
            if (api is IServiceApiV2 v2 && HandleV2(request, p, v2, caller) is { } v2Response)
            {
                return v2Response;
            }

            var status = request.Method switch
            {
                "getStatus" or "subscribe" => api.GetStatus(),
                "setProfiles" when p?.Profiles is { } names => api.SetProfiles(names),
                "pause" => api.PauseApplying(),
                "resume" => api.ResumeApplying(),
                "setProcessSet" when p?.Rule is { } rule => api.SetProcessSet(rule),
                "planProcessSet" when p?.Rule is { } rule => api.PlanProcessSet(rule),
                "removeProcessSet" when p?.App is { Length: > 0 } app => api.RemoveProcessSet(app),
                "enableProcessSet" when p is { App: { Length: > 0 } app, Enabled: { } on } => api.EnableProcessSet(app, on),
                "savePowerPlan" when p?.Plan is { } plan => api.SavePowerPlan(plan),
                "deletePowerPlan" when p?.Name is { Length: > 0 } name => api.DeletePowerPlan(name),
                "installPowerPlan" when p?.Name is { Length: > 0 } name => api.InstallPowerPlan(name, p.Force ?? false),
                "uninstallPowerPlan" when p?.Name is { Length: > 0 } name => api.UninstallPowerPlan(name),
                "importPowerPlan" when p?.Data is { Length: > 0 } data => api.ImportPowerPlan(data, p.Name, p.InstallWhole ?? false),
                "setProfiles" or "setProcessSet" or "planProcessSet" or "removeProcessSet" or "enableProcessSet"
                    or "savePowerPlan" or "deletePowerPlan" or "installPowerPlan" or "uninstallPowerPlan" or "importPowerPlan" => null,
                _ => throw new MissingMethodException(request.Method),
            };
            return status is null
                ? Error(request.Id, InvalidParams, $"{request.Method}: missing parameters (see docs/service.md).")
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Error(request.Id, Refused, $"{request.Method} failed: {ex.Message}");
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

    /// <summary>Builds a protocol v2 request line (without the newline).</summary>
    /// <param name="id">Request ID.</param>
    /// <param name="method">Method name.</param>
    /// <param name="name">Name, for <c>getProfile</c> and <c>deleteProfile</c>.</param>
    /// <param name="profile">Profile, for <c>planProfile</c> and <c>saveProfile</c>.</param>
    /// <param name="since">Sequence number, for <c>getActivity</c>.</param>
    /// <param name="client">Client name, for <c>hello</c>.</param>
    /// <returns>JSON text.</returns>
    public static string RequestV2(int id, string method, string? name = null, Profile? profile = null, long? since = null, string? client = null) =>
        JsonSerializer.Serialize(
            new RpcRequest
            {
                Id = id,
                Method = method,
                Params = name is null && profile is null && since is null && client is null
                    ? null
                    : new RpcParams { Name = name, Profile = profile, Since = since, Client = client, Protocol = client is null ? null : Protocol },
            },
            ServiceJsonContext.Default.RpcRequest);

    /// <summary>The highest protocol version this build speaks.</summary>
    public const int Protocol = 2;

    /// <summary>Reads a response line whose result is <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">Result type, one of the protocol records.</typeparam>
    /// <param name="line">The response.</param>
    /// <returns>The result.</returns>
    /// <exception cref="ServiceRpcException">The service refused the call or the answer is unreadable.</exception>
    public static T ReadResult<T>(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new ServiceRpcException("The zSets service closed the connection without an answer.");
        }

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                var message = error.TryGetProperty("message", out var m) ? m.GetString() : null;
                var code = error.TryGetProperty("code", out var c) && c.TryGetInt32(out var n) ? n : 0;
                throw new ServiceRpcException(message ?? "The zSets service refused the call.") { Code = code };
            }

            if (!root.TryGetProperty("result", out var result))
            {
                throw new ServiceRpcException("The zSets service answered without a result.");
            }

            var info = (JsonTypeInfo<T>)ServiceJsonContext.Default.GetTypeInfo(typeof(T))!;
            return result.Deserialize(info) ?? throw new ServiceRpcException("The zSets service answered with an empty result.");
        }
        catch (JsonException ex)
        {
            throw new ServiceRpcException($"Unreadable answer from the zSets service: {ex.Message}", ex);
        }
    }

    /// <summary>A status as JSON, for diagnostics.</summary>
    /// <param name="status">The status.</param>
    /// <returns>JSON text.</returns>
    public static string StatusJson(ServiceStatus status) => JsonSerializer.Serialize(status, ServiceJsonContext.Default.ServiceStatus);

    /// <summary>The <c>event</c> notification line pushed to subscribers (without the newline).</summary>
    /// <param name="notification">The event and status.</param>
    /// <returns>JSON text.</returns>
    public static string Notification(EventNotification notification) =>
        JsonSerializer.Serialize(new RpcNotification { Params = notification }, ServiceJsonContext.Default.RpcNotification);

    /// <summary>Reads a line that may be an <c>event</c> notification.</summary>
    /// <param name="line">A line from the service.</param>
    /// <returns>The notification, or null when the line is something else.</returns>
    public static EventNotification? ReadNotification(string? line)
    {
        if (string.IsNullOrWhiteSpace(line) || !line.Contains("\"method\"", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var n = JsonSerializer.Deserialize(line, ServiceJsonContext.Default.RpcNotification);
            return n is { Method: "event", Params: { } p } ? p : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The method of a request line, or null when it does not parse.</summary>
    /// <param name="line">The request.</param>
    /// <returns>The method.</returns>
    public static string? MethodOf(string line)
    {
        try
        {
            return JsonSerializer.Deserialize(line, ServiceJsonContext.Default.RpcRequest)?.Method;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? HandleV2(RpcRequest request, RpcParams? p, IServiceApiV2 api, string caller) => request.Method switch
    {
        "hello" => Result(request.Id, api.Hello(), ServiceJsonContext.Default.HelloResult),
        "getTopology" => Result(request.Id, api.GetTopology(), ServiceJsonContext.Default.TopologySnapshot),
        "listProfiles" => Result(request.Id, api.ListProfiles(), ServiceJsonContext.Default.IReadOnlyListProfileSummary),
        "getProfile" when p?.Name is { Length: > 0 } name => Result(request.Id, api.GetProfile(name), ServiceJsonContext.Default.Profile),
        "planProfile" when p?.Profile is { } profile => Result(request.Id, api.PlanProfile(profile), ServiceJsonContext.Default.ProfilePreview),
        "saveProfile" when p?.Profile is { } profile =>
            Result(request.Id, api.SaveProfile(profile, caller), ServiceJsonContext.Default.IReadOnlyListProfileSummary),
        "deleteProfile" when p?.Name is { Length: > 0 } name =>
            Result(request.Id, api.DeleteProfile(name, caller), ServiceJsonContext.Default.IReadOnlyListProfileSummary),
        "restoreNow" => Result(request.Id, api.RestoreNow(), ServiceJsonContext.Default.ServiceStatus),
        "getActivity" => Result(request.Id, api.GetActivity(p?.Since ?? 0), ServiceJsonContext.Default.ActivityPage),
        "exportDiagnostics" => Result(request.Id, api.ExportDiagnostics(), ServiceJsonContext.Default.DiagnosticsResult),
        "getProfile" or "planProfile" or "saveProfile" or "deleteProfile" =>
            Error(request.Id, InvalidParams, $"{request.Method}: missing parameters (see docs/service.md)."),
        _ => null,
    };

    private static string Result<T>(int? id, T result, JsonTypeInfo<T> info)
    {
        var idText = id is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null";
        return $"{{\"jsonrpc\":\"2.0\",\"id\":{idText},\"result\":{JsonSerializer.Serialize(result, info)}}}";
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

/// <summary>Parameters of every method; each method reads only its own.</summary>
internal sealed record RpcParams
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Profiles { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProcessSetRule? Rule { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? App { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Enabled { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PowerPlan? Plan { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Force { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Data { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? InstallWhole { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Profile? Profile { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Since { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Client { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Protocol { get; set; }
}

/// <summary>A JSON-RPC 2.0 notification pushed by the service.</summary>
internal sealed record RpcNotification
{
    public string Jsonrpc { get; set; } = "2.0";

    public string Method { get; set; } = "event";

    public EventNotification? Params { get; set; }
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
[JsonSerializable(typeof(RpcNotification))]
[JsonSerializable(typeof(HelloResult))]
[JsonSerializable(typeof(TopologySnapshot))]
[JsonSerializable(typeof(IReadOnlyList<ProfileSummary>))]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(ProfilePreview))]
[JsonSerializable(typeof(ServiceStatus))]
[JsonSerializable(typeof(ActivityPage))]
[JsonSerializable(typeof(ServiceEvent))]
[JsonSerializable(typeof(DiagnosticsResult))]
internal sealed partial class ServiceJsonContext : JsonSerializerContext;
