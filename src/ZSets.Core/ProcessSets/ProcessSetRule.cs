using System.Text.Json;
using System.Text.Json.Serialization;
using ZSets.Core.Policies;

namespace ZSets.Core.ProcessSets;

/// <summary>Which cores a Process Sets rule puts its app on.</summary>
public enum CoreTarget
{
    /// <summary>Every efficiency-core thread.</summary>
    Efficiency,
    /// <summary>Every performance-core thread.</summary>
    Performance,
    /// <summary>A layout in profile terms (<see cref="GameCores"/>).</summary>
    Custom,
}

/// <summary>
/// The cores of a rule. In JSON: <c>"efficiency"</c>, <c>"performance"</c>, or a <see cref="GameCores"/> object for a
/// custom layout (the same core picker as game profiles).
/// </summary>
[JsonConverter(typeof(ProcessSetCoresConverter))]
public sealed record ProcessSetCores
{
    /// <summary>Every efficiency-core thread.</summary>
    public static ProcessSetCores Efficiency { get; } = new() { Target = CoreTarget.Efficiency };

    /// <summary>Every performance-core thread.</summary>
    public static ProcessSetCores Performance { get; } = new() { Target = CoreTarget.Performance };

    /// <summary>The kind of target.</summary>
    public CoreTarget Target { get; init; }

    /// <summary>The layout, for <see cref="CoreTarget.Custom"/>; null otherwise.</summary>
    public GameCores? Layout { get; init; }

    /// <summary>A custom layout.</summary>
    /// <param name="layout">The layout.</param>
    /// <returns>The cores.</returns>
    public static ProcessSetCores Custom(GameCores layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return new() { Target = CoreTarget.Custom, Layout = layout };
    }

    /// <summary>Short text for reports: <c>efficiency cores</c>, <c>performance cores</c>, <c>custom</c>.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => Target switch
    {
        CoreTarget.Efficiency => "efficiency cores",
        CoreTarget.Performance => "performance cores",
        _ => "custom cores",
    };
}

/// <summary>
/// One Process Sets rule (ADR-0019): an app, by image name, and the cores it and its children run on. Only the
/// default CPU Set changes.
/// </summary>
/// <remarks>Properties have setters, not <c>init</c>, for the System.Text.Json source generator (see <see cref="Profile"/>).</remarks>
public sealed record ProcessSetRule
{
    /// <summary>Image name without <c>.exe</c>; a <c>*</c> matches any run of characters.</summary>
    public string App { get; set; } = "";

    /// <summary>Target cores.</summary>
    public ProcessSetCores Cores { get; set; } = ProcessSetCores.Efficiency;

    /// <summary>Also steer every process the app starts.</summary>
    public bool Children { get; set; } = true;

    /// <summary>False keeps the rule without applying it.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// A zSets power plan (ADR-0020), such as <c>boost</c>, to run while the app runs; null for none. The service checks
    /// that the plan exists.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Power { get; set; }

    /// <summary>Checks a rule. Fit on the CPU is checked when planning, not here.</summary>
    /// <param name="rule">The rule.</param>
    /// <exception cref="PolicyException">The rule is not valid.</exception>
    public static void Validate(ProcessSetRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var app = rule.App?.Trim() ?? "";
        if (app.Length == 0 || app.Trim('*').Length == 0)
        {
            throw new PolicyException("A Process Sets rule needs an app name, such as obs64.");
        }

        if (app.IndexOfAny(['\\', '/', ':', '"', '<', '>', '|', '?']) >= 0)
        {
            throw new PolicyException($"Process Sets rule {app}: give the image name (obs64), not a path.");
        }

        if (NeverTouchList.Find(app) is { } entry)
        {
            throw new PolicyException($"Process Sets rule {app}: zSets always leaves this app alone ({entry.Category}: {entry.Pattern}).");
        }

        if (rule.Cores is null || (rule.Cores.Target == CoreTarget.Custom) != (rule.Cores.Layout is not null))
        {
            throw new PolicyException($"Process Sets rule {app}: cores must be efficiency, performance or a layout.");
        }

        if (rule.Power is { } power && !ZSets.Core.Power.PowerPlan.IsValidName(power))
        {
            throw new PolicyException($"Process Sets rule {app}: power '{power}' is not a plan name (letters, digits, '-' and '_').");
        }

        if (rule.Cores.Layout is { } layout
            && (layout.EfficiencyClusters < 0 || (!layout.PerformanceCores && layout.EfficiencyClusters == 0)))
        {
            throw new PolicyException($"Process Sets rule {app}: the custom layout gives the app no cores.");
        }
    }

    /// <summary>Tells whether this rule is for the app (same normalized name, wildcards compared as written).</summary>
    /// <param name="app">An app name.</param>
    /// <returns>True when the names match.</returns>
    public bool IsFor(string app) =>
        string.Equals(ProcessNamePattern.Normalize(App), ProcessNamePattern.Normalize(app ?? ""), StringComparison.Ordinal);
}

/// <summary>Reads and writes <see cref="ProcessSetCores"/> as a string or a layout object.</summary>
internal sealed class ProcessSetCoresConverter : JsonConverter<ProcessSetCores>
{
    public override ProcessSetCores Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString()?.Trim().ToUpperInvariant() switch
            {
                "EFFICIENCY" => ProcessSetCores.Efficiency,
                "PERFORMANCE" => ProcessSetCores.Performance,
                var other => throw new JsonException($"Unknown cores \"{other}\": use efficiency, performance or a layout object."),
            };
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            var layout = JsonSerializer.Deserialize(ref reader, ProcessSetJsonContext.Default.GameCores)
                ?? throw new JsonException("Empty cores layout.");
            return ProcessSetCores.Custom(layout);
        }

        throw new JsonException("cores must be \"efficiency\", \"performance\" or a layout object.");
    }

    public override void Write(Utf8JsonWriter writer, ProcessSetCores value, JsonSerializerOptions options)
    {
        switch (value.Target)
        {
            case CoreTarget.Efficiency:
                writer.WriteStringValue("efficiency");
                break;
            case CoreTarget.Performance:
                writer.WriteStringValue("performance");
                break;
            default:
                JsonSerializer.Serialize(writer, value.Layout!, ProcessSetJsonContext.Default.GameCores);
                break;
        }
    }
}

/// <summary>Reads and writes rules as JSON, for the CLI and tests (the service settings embed them too).</summary>
public static class ProcessSetJson
{
    /// <summary>Serializes a rule.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>JSON text.</returns>
    public static string Serialize(ProcessSetRule rule) => JsonSerializer.Serialize(rule, ProcessSetJsonContext.Default.ProcessSetRule);

    /// <summary>Parses and validates a rule.</summary>
    /// <param name="json">JSON text.</param>
    /// <returns>The rule.</returns>
    /// <exception cref="PolicyException">The text is not a valid rule.</exception>
    public static ProcessSetRule Deserialize(string json)
    {
        ProcessSetRule rule;
        try
        {
            rule = JsonSerializer.Deserialize(json, ProcessSetJsonContext.Default.ProcessSetRule)
                ?? throw new PolicyException("The rule JSON document is empty.");
        }
        catch (JsonException ex)
        {
            throw new PolicyException($"Invalid Process Sets rule JSON: {ex.Message}", ex);
        }

        ProcessSetRule.Validate(rule);
        return rule;
    }

    /// <summary>Parses a custom core layout (a <see cref="GameCores"/> object), for <c>zsets sets add --cores file.json</c>.</summary>
    /// <param name="json">JSON text.</param>
    /// <returns>The cores.</returns>
    /// <exception cref="PolicyException">The text is not a valid layout.</exception>
    public static ProcessSetCores ParseLayout(string json)
    {
        try
        {
            var layout = JsonSerializer.Deserialize(json, ProcessSetJsonContext.Default.GameCores)
                ?? throw new PolicyException("The layout JSON document is empty.");
            return ProcessSetCores.Custom(layout);
        }
        catch (JsonException ex)
        {
            throw new PolicyException($"Invalid core layout JSON: {ex.Message}", ex);
        }
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UseStringEnumConverter = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ProcessSetRule))]
[JsonSerializable(typeof(GameCores))]
internal sealed partial class ProcessSetJsonContext : JsonSerializerContext;
