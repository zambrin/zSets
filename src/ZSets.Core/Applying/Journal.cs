using System.Text.Json;
using System.Text.Json.Serialization;
using ZSets.Core.Policies;

namespace ZSets.Core.Applying;

/// <summary>
/// The undo journal: every change zSets made to the system, with the value it replaced. Written to disk before each
/// change (write-ahead), so <c>zsets restore</c> can undo a session even after a crash or a power loss. Process changes
/// and the session power plan (<see cref="PowerPlanEntry"/>, ADR-0015) share the file.
/// </summary>
/// <remarks>Properties have setters, not <c>init</c>, for the System.Text.Json source generator (see <see cref="Profile"/>).</remarks>
public sealed record Journal
{
    /// <summary>The schema version this build writes and understands.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Format version of the document.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Name of the profile that was applied.</summary>
    public required string Profile { get; set; }

    /// <summary>When the session started.</summary>
    public DateTimeOffset StartedAtUtc { get; set; }

    /// <summary>Process ID of the zsets instance that owns the session.</summary>
    public int OwnerProcessId { get; set; }

    /// <summary>Changes in the order they were made. Restore walks them backwards.</summary>
    public IReadOnlyList<JournalEntry> Entries { get; set; } = [];
}

/// <summary>One change recorded in the <see cref="Journal"/>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(CpuSetsEntry), "cpuSets")]
[JsonDerivedType(typeof(EcoQoSEntry), "ecoQoS")]
[JsonDerivedType(typeof(PriorityEntry), "priority")]
[JsonDerivedType(typeof(PowerPlanEntry), "powerPlan")]
public abstract record JournalEntry
{
    /// <summary>When the entry was written, just before the change.</summary>
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>A change to one process.</summary>
public abstract record ProcessJournalEntry : JournalEntry
{
    /// <summary>Process ID.</summary>
    public int ProcessId { get; set; }

    /// <summary>Process creation time (FILETIME), to tell the process apart from a later one with the same ID.</summary>
    public long CreationTime { get; set; }

    /// <summary>Image name, for people reading the journal.</summary>
    public required string ProcessName { get; set; }

    /// <summary>Game or background.</summary>
    public PlanSide Side { get; set; }

    /// <summary>The process key.</summary>
    [JsonIgnore]
    public ProcessKey Key => new(ProcessId, CreationTime);
}

/// <summary>The default CPU Set was replaced.</summary>
public sealed record CpuSetsEntry : ProcessJournalEntry
{
    /// <summary>The default CPU Set before zSets (empty: none).</summary>
    public IReadOnlyList<uint> Previous { get; set; } = [];

    /// <summary>The default CPU Set zSets set.</summary>
    public IReadOnlyList<uint> Applied { get; set; } = [];
}

/// <summary>EcoQoS was turned on.</summary>
public sealed record EcoQoSEntry : ProcessJournalEntry
{
    /// <summary>Power throttling state before zSets.</summary>
    public PowerThrottlingState Previous { get; set; }

    /// <summary>Power throttling state zSets set.</summary>
    public PowerThrottlingState Applied { get; set; }
}

/// <summary>The priority class was lowered.</summary>
public sealed record PriorityEntry : ProcessJournalEntry
{
    /// <summary>Priority class before zSets.</summary>
    public PriorityClass Previous { get; set; }

    /// <summary>Priority class zSets set.</summary>
    public PriorityClass Applied { get; set; }

    /// <summary>
    /// True when zSets did not set the class itself: the process inherited it at start from a parent zSets lowered.
    /// <see cref="Previous"/> is then the class it would have had.
    /// </summary>
    public bool Inherited { get; set; }
}

/// <summary>
/// A session power plan was created and activated (ADR-0015). Recorded before the plan is created, with the GUID it will
/// get, so restore can always find it.
/// </summary>
public sealed record PowerPlanEntry : JournalEntry
{
    /// <summary>The plan that was active before; it is reactivated on restore.</summary>
    public Guid PreviousScheme { get; set; }

    /// <summary>Name of the previous plan, for people reading the journal.</summary>
    public string PreviousSchemeName { get; set; } = string.Empty;

    /// <summary>The plan zSets created; it is deleted on restore.</summary>
    public Guid SessionScheme { get; set; }

    /// <summary>Name of the plan zSets created.</summary>
    public string SessionSchemeName { get; set; } = string.Empty;
}

/// <summary>The journal file could not be read.</summary>
public sealed class JournalException : Exception
{
    /// <summary>Creates the exception.</summary>
    public JournalException()
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">Message.</param>
    public JournalException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">Message.</param>
    /// <param name="innerException">Cause.</param>
    public JournalException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Reads and writes <see cref="Journal"/> as JSON.</summary>
public static class JournalJson
{
    /// <summary>Serializes a journal.</summary>
    /// <param name="journal">The journal.</param>
    /// <returns>Indented JSON.</returns>
    public static string Serialize(Journal journal) => JsonSerializer.Serialize(journal, JournalJsonContext.Default.Journal);

    /// <summary>Parses a journal.</summary>
    /// <param name="json">JSON text.</param>
    /// <returns>The journal.</returns>
    /// <exception cref="JournalException">The text is not a journal this build understands.</exception>
    public static Journal Deserialize(string json)
    {
        Journal journal;
        try
        {
            journal = JsonSerializer.Deserialize(json, JournalJsonContext.Default.Journal)
                ?? throw new JournalException("The journal is empty.");
        }
        catch (JsonException ex)
        {
            throw new JournalException($"Invalid journal JSON: {ex.Message}", ex);
        }

        if (journal.SchemaVersion != Journal.CurrentSchemaVersion)
        {
            throw new JournalException(
                $"The journal has schema version {journal.SchemaVersion}; this zsets understands {Journal.CurrentSchemaVersion}.");
        }

        return journal;
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UseStringEnumConverter = true,
    RespectNullableAnnotations = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(Journal))]
internal sealed partial class JournalJsonContext : JsonSerializerContext;
