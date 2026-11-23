using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>Target requirements, the legal targets for them, and the checks a target must pass again on resolution.</summary>
public sealed partial record GameState
{
    private const string UnsupportedTargetType = "unsupported_target_type";
    private const string MultipleTargets = "multiple_targets";
    private const string TargetAny = "any_target";
    private const string TargetCreature = "creature";
    private const string TargetArtifact = "artifact";
    private const string TargetArtifactEnchantmentOrPlaneswalker = "artifact_enchantment_or_planeswalker";
    private const string TargetNonlandPermanent = "nonland_permanent";
    private const string TargetOpponentPlayer = "opponent_player";
    private const string TargetPlayer = "player";
    private const string TargetSpell = "spell";

    /// <summary>
    /// The single-target requirement of a card's effects; null when no effect targets, and an
    /// unsupported requirement for an unknown or multiple target kinds.
    /// </summary>
    internal static TargetRequirement? TargetRequirementOf(GameObject card)
    {
        ImmutableArray<string> kinds =
        [
            .. card.Characteristics.Effects
                .Select(TargetKindOf)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal),
        ];
        if (kinds.IsEmpty)
        {
            return null;
        }

        if (kinds.Length > 1)
        {
            return Unsupported(MultipleTargets);
        }

        return RequirementType(kinds[0]) is { } type ? new TargetRequirement { Type = type } : Unsupported(UnsupportedTargetType);
    }

    /// <summary>The legal targets for a requirement, in a stable order; none for an unsupported requirement.</summary>
    internal ImmutableArray<Target> TargetOptions(string playerId, TargetRequirement requirement) => requirement.Type switch
    {
        TargetRequirementType.AnyTarget => [.. LivingPlayerTargets(null), .. ObjectTargets(static card => card.Characteristics.IsCreature)],
        TargetRequirementType.OpponentPlayer => LivingPlayerTargets(playerId),
        TargetRequirementType.Player => LivingPlayerTargets(null),
        TargetRequirementType.Creature => ObjectTargets(static card => card.Characteristics.IsCreature),
        TargetRequirementType.Artifact => ObjectTargets(IsArtifact),
        TargetRequirementType.ArtifactEnchantmentOrPlaneswalker => ObjectTargets(IsArtifactEnchantmentOrPlaneswalker),
        TargetRequirementType.NonlandPermanent => ObjectTargets(static card => !IsLand(card)),
        TargetRequirementType.Spell =>
        [
            .. StableSort.ByOrdinal(Stack.Where(static item => item.Type == StackItemType.Spell), static item => item.Id)
                .Select(static item => new Target { Id = item.Id, Type = TargetType.StackItem }),
        ],
        _ => [],
    };

    /// <summary>The first chosen target of a stack item, or null when it has none.</summary>
    private static Target? SelectedTarget(StackItem item) => item.Payload.Targets.IsDefaultOrEmpty ? null : item.Payload.Targets[0];

    /// <summary>The selected target's identifier when it has the given type; otherwise null.</summary>
    private static string? SelectedTargetId(StackItem item, TargetType type) =>
        SelectedTarget(item) is { } target && target.Type == type ? target.Id : null;

    private bool IsLivePlayer(string playerId) => Players.TryGetValue(playerId, out var player) && !player.HasLost;

    private bool IsLiveCreature(string objectId) => FindBattlefieldObject(objectId) is { } card && card.Characteristics.IsCreature;

    private StackItem? FindStackSpell(string stackItemId) =>
        Stack.FirstOrDefault(item => item.Type == StackItemType.Spell && string.Equals(item.Id, stackItemId, StringComparison.Ordinal));

    /// <summary>True when the object is a destroy target of the given kind: a creature, or an artifact, enchantment, or planeswalker.</summary>
    private static bool MatchesDestroyTarget(GameObject card, string target) => target switch
    {
        TargetCreature => card.Characteristics.IsCreature,
        TargetArtifactEnchantmentOrPlaneswalker => IsArtifactEnchantmentOrPlaneswalker(card),
        _ => false,
    };

    /// <summary>True when the object is an exile target of the given kind: a creature, or a nonland permanent.</summary>
    private static bool MatchesExileTarget(GameObject card, string target) => target switch
    {
        TargetCreature => card.Characteristics.IsCreature,
        TargetNonlandPermanent => !IsLand(card),
        _ => false,
    };

    private static bool IsArtifactEnchantmentOrPlaneswalker(GameObject card) =>
        card.Characteristics.CardTypes.Any(static type => type is "Artifact" or "Enchantment" or "Planeswalker");

    private ImmutableArray<Target> LivingPlayerTargets(string? exceptPlayerId) =>
    [
        .. Players.Values
            .Where(player => !player.HasLost && !string.Equals(player.Id, exceptPlayerId, StringComparison.Ordinal))
            .Select(static player => new Target { Id = player.Id, Type = TargetType.Player }),
    ];

    private ImmutableArray<Target> ObjectTargets(Func<GameObject, bool> matches) =>
    [
        .. StableSort.ByOrdinal(BattlefieldObjects().Where(matches), static card => card.Id)
            .Select(static card => new Target { Id = card.Id, Type = TargetType.GameObject }),
    ];

    private static TargetRequirement Unsupported(string reason) =>
        new() { Type = TargetRequirementType.Unsupported, Min = 0, Max = 0, Reason = reason };

    /// <summary>The target kind an effect names, if it names one.</summary>
    private static string? TargetKindOf(CapabilityEffect effect) => effect switch
    {
        AttachmentEffect attachment => attachment.Target,
        DrawCardsEffect draw => draw.Target,
        ExileGraveyardEffect exile => exile.Target,
        DamageEffect damage => damage.Target,
        UntapEffect untap => untap.Target,
        DestroyEffect destroy => destroy.Target,
        ExileEffect exile => exile.Target,
        CounterSpellEffect counter => counter.Target,
        _ => null,
    };

    private static TargetRequirementType? RequirementType(string kind) => kind switch
    {
        TargetAny => TargetRequirementType.AnyTarget,
        TargetArtifact => TargetRequirementType.Artifact,
        TargetArtifactEnchantmentOrPlaneswalker => TargetRequirementType.ArtifactEnchantmentOrPlaneswalker,
        TargetCreature => TargetRequirementType.Creature,
        TargetNonlandPermanent => TargetRequirementType.NonlandPermanent,
        TargetOpponentPlayer => TargetRequirementType.OpponentPlayer,
        TargetPlayer => TargetRequirementType.Player,
        TargetSpell => TargetRequirementType.Spell,
        _ => null,
    };
}
