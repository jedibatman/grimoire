using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The current turn number, phase, and step.</summary>
public sealed record TurnState : ICanonicalRecord
{
    internal TurnState()
    {
    }

    public long Number { get; internal init; } = 1;

    public TurnPhase Phase { get; internal init; }

    public TurnStep Step { get; internal init; }

    /// <summary>True once the active player has taken this draw step's draw; false in every other step.</summary>
    public bool DrawStepDrawn { get; internal init; }

    /// <summary>
    /// Players who drew from an empty library since the last state-based-action check, in draw
    /// order. The value carries across steps and turns; the next check makes each listed player lose
    /// and clears it.
    /// </summary>
    public ImmutableArray<string> EmptyLibraryDrawPlayerIds { get; internal init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("number", Number)
        .Field("phase", CanonicalNames.Of(Phase))
        .Field("step", CanonicalNames.Of(Step))
        .Field("drawStepDrawn", DrawStepDrawn)
        .Field("emptyLibraryDrawPlayerIds", EmptyLibraryDrawPlayerIds)
        .EndObject();
}

/// <summary>Opening-hand bookkeeping: mulligans taken, cards owed to the bottom, and who has kept.</summary>
public sealed record SetupState : ICanonicalRecord
{
    internal SetupState()
    {
    }

    public SetupPhase Phase { get; internal init; }

    public string? StartingPlayerId { get; internal init; }

    public long OpeningHandSize { get; internal init; }

    public bool MultiplayerFirstDrawSkipped { get; internal init; }

    /// <summary>Mulligans taken by player identifier.</summary>
    public ImmutableSortedDictionary<string, long> MulligansTaken { get; internal init; } = SortedKeyed.Empty<long>();

    /// <summary>Cards each player must put on the bottom, by player identifier.</summary>
    public ImmutableSortedDictionary<string, long> BottomCounts { get; internal init; } = SortedKeyed.Empty<long>();

    /// <summary>This round's declarations by player identifier.</summary>
    public ImmutableSortedDictionary<string, MulliganDeclaration> MulliganDeclarations { get; internal init; } =
        SortedKeyed.Empty<MulliganDeclaration>();

    public ImmutableArray<string> KeptPlayerIds { get; internal init; } = [];

    public ImmutableArray<string> BottomedPlayerIds { get; internal init; } = [];

    public ImmutableArray<string> WaitingBottomPlayerIds { get; internal init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("phase", CanonicalNames.Of(Phase))
        .Field("startingPlayerId", StartingPlayerId)
        .Field("openingHandSize", OpeningHandSize)
        .Field("multiplayerFirstDrawSkipped", MultiplayerFirstDrawSkipped)
        .Field("mulligansTaken", MulligansTaken)
        .Field("bottomCounts", BottomCounts)
        .FieldMap("mulliganDeclarations", MulliganDeclarations, static (inner, declaration) => inner.WriteString(CanonicalNames.Of(declaration)))
        .Field("keptPlayerIds", KeptPlayerIds)
        .Field("bottomedPlayerIds", BottomedPlayerIds)
        .Field("waitingBottomPlayerIds", WaitingBottomPlayerIds)
        .EndObject();
}

/// <summary>This turn's combat: attackers and their defenders, blockers and their attackers, and who has declared.</summary>
public sealed record CombatState : ICanonicalRecord
{
    internal CombatState()
    {
    }

    public CombatPhase Phase { get; internal init; }

    /// <summary>The defending player of each attacking object.</summary>
    public ImmutableSortedDictionary<string, string> Attackers { get; internal init; } = SortedKeyed.Empty<string>();

    /// <summary>Attacking object identifiers in declaration order.</summary>
    public ImmutableArray<string> AttackOrder { get; internal init; } = [];

    /// <summary>The attacking object each blocking object blocks.</summary>
    public ImmutableSortedDictionary<string, string> Blockers { get; internal init; } = SortedKeyed.Empty<string>();

    public ImmutableArray<string> RequiredBlockerPlayerIds { get; internal init; } = [];

    public ImmutableArray<string> DeclaredBlockerPlayerIds { get; internal init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("phase", CanonicalNames.Of(Phase))
        .Field("attackers", Attackers)
        .Field("attackOrder", AttackOrder)
        .Field("blockers", Blockers)
        .Field("requiredBlockerPlayerIds", RequiredBlockerPlayerIds)
        .Field("declaredBlockerPlayerIds", DeclaredBlockerPlayerIds)
        .EndObject();
}

/// <summary>Commander bookkeeping by commander designation identifier.</summary>
public sealed record CommanderState : ICanonicalRecord
{
    internal CommanderState()
    {
    }

    /// <summary>The tax on each commander's next cast.</summary>
    public ImmutableSortedDictionary<string, long> Tax { get; internal init; } = SortedKeyed.Empty<long>();

    /// <summary>How many times each commander was cast from the command zone.</summary>
    public ImmutableSortedDictionary<string, long> Casts { get; internal init; } = SortedKeyed.Empty<long>();

    /// <summary>Combat damage dealt to each player, by player identifier, then by commander.</summary>
    public ImmutableSortedDictionary<string, ImmutableSortedDictionary<string, long>> Damage { get; internal init; } =
        SortedKeyed.Empty<ImmutableSortedDictionary<string, long>>();

    /// <summary>
    /// Commanders a state-based action put into a graveyard whose owners have yet to choose whether
    /// to return them to the command zone (rule 903.9a), in the order they died.
    /// </summary>
    public ImmutableArray<CommanderZoneChoice> ZoneChoices { get; internal init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("tax", Tax)
        .Field("casts", Casts)
        .FieldMap("damage", Damage, static (inner, byCommander) => inner.WriteMap(byCommander, static (value, damage) => value.WriteInteger(damage)))
        .FieldRecords("zoneChoices", ZoneChoices)
        .EndObject();
}

/// <summary>A pending command-zone choice: the dead commander's object in its owner's graveyard.</summary>
public sealed record CommanderZoneChoice : ICanonicalRecord
{
    internal CommanderZoneChoice()
    {
    }

    public string ObjectId { get; internal init; } = string.Empty;

    public string OwnerId { get; internal init; } = string.Empty;

    public string CommanderDesignationId { get; internal init; } = string.Empty;

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("objectId", ObjectId)
        .Field("ownerId", OwnerId)
        .Field("commanderDesignationId", CommanderDesignationId)
        .EndObject();
}
