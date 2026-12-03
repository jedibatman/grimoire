using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>
/// One capability of the embedded taxonomy: its id, display name, kind, rule numbers, and
/// <c>present</c> flag. <see cref="CapabilityTaxonomy.Ordered"/> keeps the file's order.
/// </summary>
internal sealed record TaxonomyCapability(string Id, string Name, string Kind, ImmutableArray<string> Rules)
{
    /// <summary>Whether the engine implements the capability: the file's <c>present</c> flag.</summary>
    public bool Present { get; init; }
}

/// <summary>
/// The committed capability taxonomy (<c>scripts/rules-coverage/data/capability-taxonomy.json</c>),
/// embedded in the server assembly at build time. Catalog reads each capability's <c>id</c>,
/// <c>name</c>, <c>kind</c>, <c>rules</c>, and <c>present</c> flag, and the file's order, and
/// nothing else; rules are rule numbers only.
/// </summary>
internal sealed class CapabilityTaxonomy
{
    /// <summary>The embedded resource's fixed logical name, set in the server project.</summary>
    public const string ResourceName = "Grimoire.Server.capability-taxonomy.json";

    /// <summary>The taxonomy schema this reader accepts.</summary>
    public const string Schema = "capability-taxonomy-v1";

    private static readonly Lazy<CapabilityTaxonomy> EmbeddedTaxonomy = new(LoadEmbedded);

    private CapabilityTaxonomy(ImmutableArray<TaxonomyCapability> ordered)
    {
        Ordered = ordered;
        Capabilities = ordered.ToFrozenDictionary(static capability => capability.Id, StringComparer.Ordinal);
    }

    /// <summary>The taxonomy embedded in this assembly, read once per process.</summary>
    public static CapabilityTaxonomy Embedded => EmbeddedTaxonomy.Value;

    /// <summary>Every capability by id.</summary>
    public FrozenDictionary<string, TaxonomyCapability> Capabilities { get; }

    /// <summary>Every capability in the file's order.</summary>
    public ImmutableArray<TaxonomyCapability> Ordered { get; }

    /// <summary>The capability with <paramref name="id"/>, or null when the taxonomy has none.</summary>
    public TaxonomyCapability? Find(string id) => Capabilities.GetValueOrDefault(id);

    /// <summary>Reads a taxonomy document; throws <see cref="InvalidDataException"/> when it is not one.</summary>
    public static CapabilityTaxonomy Parse(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.String ||
            !string.Equals(schema.GetString(), Schema, StringComparison.Ordinal) ||
            !root.TryGetProperty("capabilities", out var capabilities) || capabilities.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"The capability taxonomy is not a {Schema} document.");
        }

        var byId = new Dictionary<string, TaxonomyCapability>(StringComparer.Ordinal);
        var ordered = ImmutableArray.CreateBuilder<TaxonomyCapability>();
        foreach (var capability in capabilities.EnumerateArray())
        {
            var parsed = new TaxonomyCapability(
                Text(capability, "id"),
                Text(capability, "name"),
                Text(capability, "kind"),
                capability.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Array
                    ? [.. rules.EnumerateArray().Select(static rule => rule.ValueKind == JsonValueKind.String
                        ? rule.GetString()!
                        : throw new InvalidDataException("A capability rule is not a string."))]
                    : throw new InvalidDataException("A capability has no rules list."))
            {
                Present = capability.TryGetProperty("present", out var present) && present.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? present.GetBoolean()
                    : throw new InvalidDataException("A capability has no present flag."),
            };
            if (!byId.TryAdd(parsed.Id, parsed))
            {
                throw new InvalidDataException($"The capability taxonomy lists {parsed.Id} twice.");
            }

            ordered.Add(parsed);
        }

        return new CapabilityTaxonomy(ordered.ToImmutable());
    }

    private static CapabilityTaxonomy LoadEmbedded()
    {
        using var stream = typeof(CapabilityTaxonomy).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded capability taxonomy {ResourceName} is missing.");
        return Parse(stream);
    }

    private static string Text(JsonElement capability, string name) =>
        capability.ValueKind == JsonValueKind.Object &&
        capability.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String &&
        value.GetString() is { Length: > 0 } text
            ? text
            : throw new InvalidDataException($"A capability has no {name}.");
}
