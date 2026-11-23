using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Snapshots;

/// <summary>
/// The immutable inputs of one simulation. Its digest binds a replay to these inputs and to the
/// engine version and shuffle algorithm it was built under; a missing manifest is null.
/// </summary>
public sealed record SnapshotBundle : ICanonicalRecord
{
    public RulesetManifest? Ruleset { get; init; }

    public BanlistManifest? Banlist { get; init; }

    public CatalogManifest? Catalog { get; init; }

    public CapabilityBundle? Capabilities { get; init; }

    /// <summary>The engine version this bundle binds, from <see cref="RulesContract"/>.</summary>
    public string EngineVersion { get; } = RulesContract.EngineVersion;

    /// <summary>The shuffle algorithm this bundle binds, from <see cref="RulesContract"/>.</summary>
    public string ShuffleAlgorithm { get; } = RulesContract.ShuffleAlgorithm;

    /// <summary>The lowercase hex digest of <c>["bundle", bundle]</c>.</summary>
    public string Digest() => CanonicalHash.OfRecord(CanonicalHash.BundleTag, this);

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("ruleset", Ruleset)
        .Field("banlist", Banlist)
        .Field("catalog", Catalog)
        .Field("capabilities", Capabilities)
        .Field("engineVersion", EngineVersion)
        .Field("shuffleAlgorithm", ShuffleAlgorithm)
        .EndObject();
}
