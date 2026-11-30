using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>Costs, cost requests, cost reducers, and commander tax.</summary>
public sealed partial record GameState
{
    private const long CommanderTaxIncrement = 2;
    private const string ArtifactSpellsScope = "controller_artifact_spells";
    private const string AuraSpellsScope = "controller_aura_spells";

    /// <summary>Adds the commander-tax increment to the designated commander's next cast; the caller supplies the cause.</summary>
    internal RulesResult<GameState> IncrementCommanderTax(string commanderDesignationId, EventCause cause)
    {
        if (!Commander.Tax.TryGetValue(commanderDesignationId, out var tax))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.UnknownCommanderDesignation);
        }

        var casts = CountFor(Commander.Casts, commanderDesignationId) + 1;
        tax += CommanderTaxIncrement;
        var game = this with
        {
            Commander = Commander with
            {
                Casts = Commander.Casts.SetItem(commanderDesignationId, casts),
                Tax = Commander.Tax.SetItem(commanderDesignationId, tax),
            },
        };
        return RulesResult.Success(game.AppendEvent(
            GameEventTypes.CommanderTaxIncreased,
            null,
            null,
            null,
            RulesValue.Map([("commander_designation_id", commanderDesignationId), ("casts", casts), ("tax", tax)]),
            cause));
    }

    /// <summary>
    /// The cost a legal cast action describes: the printed cost, commander tax from the command
    /// zone, generic reductions from the caster's permanents, and the total, with whether the pool
    /// pays it. Null when the printed cost has a symbol the engine does not support.
    /// </summary>
    internal CostRequest? CastingCostRequest(string playerId, GameObject card, Zone sourceZone)
    {
        if (!ManaPayment.TryParseCost(card.Characteristics.ManaCost, out var printed))
        {
            return null;
        }

        var tax = CommanderTaxFor(card, sourceZone);
        var (total, reductions) = ApplyCostReductions(playerId, card, ManaPayment.AddGeneric(printed, tax));
        return new CostRequest
        {
            SourceZone = sourceZone,
            Base = printed,
            Additions = tax > 0 ? [new CostAdjustment { Type = "commander_tax", Generic = tax }] : [],
            Reductions = reductions,
            Total = total,
            Payable = ManaPayment.CanPay(total, ManaPoolOf(playerId), CastCardTypes(card)),
        };
    }

    /// <summary>
    /// The cost of casting <paramref name="card"/> with X = <paramref name="xValue"/>: the printed
    /// cost plus X and commander tax, less the caster's generic reductions. Null is free; a failure
    /// is <c>unsupported_mana_cost</c>.
    /// </summary>
    internal RulesResult<Cost?> CastingCost(string playerId, GameObject card, Zone sourceZone, long xValue)
    {
        if (!ManaPayment.TryParseCost(card.Characteristics.ManaCost, out var printed))
        {
            return RulesResult.Failure<Cost?>(RulesErrorCodes.UnsupportedManaCost);
        }

        var taxed = ManaPayment.AddGeneric(ManaPayment.AddGeneric(printed, xValue), CommanderTaxFor(card, sourceZone));
        return RulesResult.Success(ApplyCostReductions(playerId, card, taxed).Total);
    }

    /// <summary>True when the pool pays the cast with X = 0.</summary>
    internal bool CastPayable(string playerId, GameObject card, Zone sourceZone)
    {
        var cost = CastingCost(playerId, card, sourceZone, 0);
        return cost.IsSuccess && ManaPayment.CanPay(cost.Value, ManaPoolOf(playerId), CastCardTypes(card));
    }

    /// <summary>The X values the pool can pay for, from 0 up to the largest; empty when not even X = 0 is payable.</summary>
    internal ImmutableArray<long> PayableXValues(string playerId, GameObject card, Zone sourceZone)
    {
        var pool = ManaPoolOf(playerId);
        var castTypes = CastCardTypes(card);
        // Generic reductions pay for part of X, so the search starts above the pool's total by every reduction that applies.
        var reducible = Players[playerId].Zones.Battlefield
            .SelectMany(static source => source.Characteristics.Effects.OfType<CostReductionEffect>())
            .Where(effect => ReducesCostOf(effect, card))
            .Sum(static effect => effect.Generic);
        for (var x = ManaPayment.PayableTotal(pool, castTypes) + reducible; x >= 0; x--)
        {
            var cost = CastingCost(playerId, card, sourceZone, x);
            if (cost.IsSuccess && ManaPayment.CanPay(cost.Value, pool, castTypes))
            {
                return [.. Enumerable.Range(0, (int)x + 1).Select(static value => (long)value)];
            }
        }

        return [];
    }

    /// <summary>The spend context of a cast: the card types restricted mana may pay for.</summary>
    internal static ImmutableArray<string> CastCardTypes(GameObject card) => card.Characteristics.CardTypes;

    /// <summary>Records a cast from the command zone: one more cast and two more tax.</summary>
    internal GameState RecordCommanderCast(string playerId, GameObject card, Zone sourceZone)
    {
        if (sourceZone != Zone.Command || card.CommanderDesignationId is not { } designationId)
        {
            return this;
        }

        var casts = CountFor(Commander.Casts, designationId) + 1;
        var tax = CountFor(Commander.Tax, designationId) + CommanderTaxIncrement;
        var game = this with
        {
            Commander = Commander with
            {
                Casts = Commander.Casts.SetItem(designationId, casts),
                Tax = Commander.Tax.SetItem(designationId, tax),
            },
        };
        return game.AppendEvent(
            GameEventTypes.CommanderCastRecorded,
            playerId,
            null,
            null,
            RulesValue.Map([("commander_designation_id", designationId), ("casts", casts), ("tax", tax)]),
            EventCause.PlayerAction(playerId, card));
    }

    /// <summary>The tax on a commander cast from the command zone; 0 otherwise.</summary>
    private long CommanderTaxFor(GameObject card, Zone sourceZone) =>
        sourceZone == Zone.Command && card.CommanderDesignationId is { } designationId ? CountFor(Commander.Tax, designationId) : 0;

    /// <summary>
    /// Applies the generic reductions of the caster's permanents, in battlefield order. Each reduces
    /// what generic mana is left and is listed only when it reduced something.
    /// </summary>
    private (Cost? Total, ImmutableArray<CostAdjustment> Reductions) ApplyCostReductions(string playerId, GameObject card, Cost? cost)
    {
        var reductions = ImmutableArray.CreateBuilder<CostAdjustment>();
        foreach (var source in Players[playerId].Zones.Battlefield)
        {
            foreach (var reduction in source.Characteristics.Effects.OfType<CostReductionEffect>().Where(effect => ReducesCostOf(effect, card)))
            {
                var applied = Math.Min(cost?.Generic ?? 0, reduction.Generic);
                if (applied <= 0)
                {
                    continue;
                }

                cost = ManaPayment.ReduceGeneric(cost, applied);
                reductions.Add(new CostAdjustment
                {
                    Type = "cost_reduction",
                    Generic = applied,
                    Scope = reduction.Scope,
                    SourceObjectId = source.Id,
                    SourceCardId = source.CardId,
                });
            }
        }

        return (cost, reductions.ToImmutable());
    }

    /// <summary>A positive reduction of artifact spells applies to artifacts; of Aura spells, to Auras.</summary>
    private static bool ReducesCostOf(CostReductionEffect reduction, GameObject card) =>
        reduction.Generic > 0 && reduction.Scope switch
        {
            ArtifactSpellsScope => IsArtifact(card),
            AuraSpellsScope => HasSubtype(card, "Aura"),
            _ => false,
        };

    /// <summary>The label of an X option.</summary>
    private static string XLabel(long value) => "X = " + value.ToString(CultureInfo.InvariantCulture);
}
