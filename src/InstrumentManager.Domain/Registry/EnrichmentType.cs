using System.Text.Json;
using System.Text.RegularExpressions;
using InstrumentManager.Contracts;

namespace InstrumentManager.Domain.Registry;

/// <summary>
/// A type of enrichment registered in the Registry, keyed by its name. It says what the content looks like and where
/// it goes, never who produces it.
/// </summary>
public sealed partial record EnrichmentType
{
    private readonly PayloadSchema _current;
    private readonly PayloadSchema? _previous;

    public EnrichmentType(
        string name,
        int version,
        JsonElement payloadSchema,
        EnrichmentShape shape,
        EnrichmentDestination destination,
        Criticality criticality,
        IReadOnlyList<string> audiences,
        PreviousPayloadSchema? previousSchema = null)
    {
        ArgumentNullException.ThrowIfNull(audiences);
        if (!NamePattern().IsMatch(name ?? ""))
            throw new ArgumentException("The type name takes letters, digits and hyphens, starting with a letter.", nameof(name));
        if (version < 1)
            throw new ArgumentOutOfRangeException(nameof(version), version, "The schema version starts at 1.");
        if (previousSchema is not null && (previousSchema.Version < 1 || previousSchema.Version >= version))
            throw new ArgumentException("The previous schema must have a lower version.", nameof(previousSchema));
        if (audiences.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Blank audience.", nameof(audiences));

        Name = name!;
        Version = version;
        _current = Registry.PayloadSchema.Compile(payloadSchema);
        _previous = previousSchema is null ? null : Registry.PayloadSchema.Compile(previousSchema.PayloadSchema);

        // The caller may dispose the document that owns the elements.
        PayloadSchema = payloadSchema.Clone();
        PreviousSchema = previousSchema is null
            ? null
            : previousSchema with { PayloadSchema = previousSchema.PayloadSchema.Clone() };
        Shape = Guard.Defined(shape, nameof(shape));
        Destination = Guard.Defined(destination, nameof(destination));
        Criticality = Guard.Defined(criticality, nameof(criticality));
        Audiences = audiences;
    }

    public string Name { get; }

    /// <summary>Version of <see cref="PayloadSchema"/>, which the items cite. It is not the version of this item in the Registry.</summary>
    public int Version { get; }

    /// <summary>JSON Schema of the content.</summary>
    public JsonElement PayloadSchema { get; }

    public EnrichmentShape Shape { get; }

    public EnrichmentDestination Destination { get; }

    /// <summary>Drives the deadline of the approval.</summary>
    public Criticality Criticality { get; }

    /// <summary>Who may read the type (<c>internal</c>, <c>partner:&lt;id&gt;</c>). Empty: nobody.</summary>
    public IReadOnlyList<string> Audiences { get; }

    /// <summary>Remove it to retire the version.</summary>
    public PreviousPayloadSchema? PreviousSchema { get; }

    /// <summary>The schema of a version, or null when the type does not accept it.</summary>
    public PayloadSchema? SchemaOf(int version) =>
        version == Version ? _current : version == PreviousSchema?.Version ? _previous : null;

    // The name goes in message keys ("source:type:key") and in lists ("include=a,b").
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9-]*\\z")]
    private static partial Regex NamePattern();
}
