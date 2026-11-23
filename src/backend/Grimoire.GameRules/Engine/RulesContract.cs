namespace Grimoire.GameRules.Engine;

/// <summary>
/// The library's published contract versions. A change to the canonical encoding publishes a new
/// <see cref="HashFormat"/>; a change to rules behavior or the state model publishes a new
/// <see cref="EngineVersion"/>. The capability bundle version is a bundle input.
/// </summary>
public static class RulesContract
{
    /// <summary>The canonical hash format.</summary>
    public static string HashFormat => "canonical-json-sha256-v1";

    /// <summary>The rules engine version, bound into every snapshot bundle digest.</summary>
    public static string EngineVersion => "rules-engine-1";

    /// <summary>The seeded shuffle algorithm, bound into every snapshot bundle digest.</summary>
    public static string ShuffleAlgorithm => "sha256-rank-v1";

    /// <summary>The executable capability schema version.</summary>
    public static string CapabilitySchemaVersion => "capability-schema-1";
}
