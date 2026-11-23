using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Scenarios;

/// <summary>
/// The deterministic summary of a scenario run: the final state's status and hash, whether a replay
/// of the trace reached the same hash, the versions it ran under, the cards and rules it could not
/// play, and per-player counts.
/// </summary>
public sealed record ScenarioSummary
{
    internal ScenarioSummary()
    {
    }

    public GameStatus Status { get; internal init; }

    public Format Format { get; internal init; } = Format.Commander;

    public string Seed { get; internal init; } = string.Empty;

    public string Policy { get; internal init; } = Scenario.ScriptedPolicy;

    public long ActionCount { get; internal init; }

    public long EventCount { get; internal init; }

    public string StateHash { get; internal init; } = string.Empty;

    /// <summary>The state hash the replay of the trace reached.</summary>
    public string ReplayStateHash { get; internal init; } = string.Empty;

    /// <summary>True when the replay reached <see cref="StateHash"/>.</summary>
    public bool ReplayVerified { get; internal init; }

    public string SnapshotDigest { get; internal init; } = string.Empty;

    public string ReplaySnapshotDigest { get; internal init; } = string.Empty;

    public ScenarioVersions Versions { get; internal init; } = new();

    public ScenarioUnsupported Unsupported { get; internal init; } = new();

    /// <summary>Per-player counts by player identifier.</summary>
    public ImmutableSortedDictionary<string, ScenarioPlayerSummary> Players { get; internal init; } = SortedKeyed.Empty<ScenarioPlayerSummary>();

    public RulesMap Metadata { get; internal init; } = RulesValue.EmptyMap;
}

/// <summary>The versions a scenario ran under; a missing manifest's version is null.</summary>
public sealed record ScenarioVersions
{
    internal ScenarioVersions()
    {
    }

    public string Engine { get; internal init; } = string.Empty;

    public string ShuffleAlgorithm { get; internal init; } = string.Empty;

    public string? Capabilities { get; internal init; }

    public string? Ruleset { get; internal init; }

    public string? Banlist { get; internal init; }

    public string? Catalog { get; internal init; }
}

/// <summary>What a scenario could not play: seat cards that are unsupported or missing, and unmodeled rules.</summary>
public sealed record ScenarioUnsupported
{
    internal ScenarioUnsupported()
    {
    }

    /// <summary>The seat cards that are unsupported or missing, in ordinal order.</summary>
    public ImmutableArray<string> CardIds { get; internal init; } = [];

    /// <summary>The seat cards the capability bundle lacks, in ordinal order.</summary>
    public ImmutableArray<string> MissingCardIds { get; internal init; } = [];

    /// <summary>The rules the scenario declared unmodeled.</summary>
    public ImmutableArray<string> Rules { get; internal init; } = [];

    /// <summary>True when the capability bundle lacks a seat card or is absent.</summary>
    public bool CatalogInsufficient { get; internal init; }
}

/// <summary>One player's life, loss, and zone sizes at the end of a scenario.</summary>
public sealed record ScenarioPlayerSummary
{
    internal ScenarioPlayerSummary()
    {
    }

    public long Life { get; internal init; }

    public bool HasLost { get; internal init; }

    public long LibraryCount { get; internal init; }

    public long HandCount { get; internal init; }

    public long BattlefieldCount { get; internal init; }

    public long GraveyardCount { get; internal init; }

    public long CommandCount { get; internal init; }
}
