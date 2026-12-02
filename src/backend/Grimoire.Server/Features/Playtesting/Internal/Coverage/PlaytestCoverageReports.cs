using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;

namespace Grimoire.Server.Features.Playtesting.Internal.Coverage;

/// <summary>One seat's coverage: its readiness and its unsupported cards grouped by requirement.</summary>
/// <param name="Readiness">The seat's readiness, as the readiness report holds it.</param>
/// <param name="UnsupportedCards">The seat's unsupported cards, once each, in the readiness blocker's order.</param>
/// <param name="RequirementGroups">The rules library's grouping of <paramref name="UnsupportedCards"/>.</param>
internal sealed record PlaytestDeckCoverage(
    PlaytestDeckReadiness Readiness,
    ImmutableArray<CoverageCard> UnsupportedCards,
    ImmutableArray<CoverageGroup> RequirementGroups)
{
    /// <summary>Prints the seat and the counts only: never a deck or card identifier or name.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(CultureInfo.InvariantCulture, $"PlayerId = {Readiness.PlayerId}, UnsupportedCount = {UnsupportedCards.Length}, GroupCount = {RequirementGroups.Length}");
        return true;
    }
}

/// <summary>
/// The selected-table coverage report: the readiness report and the table built from the same
/// inputs, with each seat's unsupported cards grouped by the rules library.
/// </summary>
internal sealed record PlaytestTableCoverage(
    PlaytestReadinessReport Readiness,
    PlaytestTable Table,
    ImmutableArray<PlaytestDeckCoverage> Decks)
{
    /// <summary>The distinct cards of the four decks that have a catalog snapshot.</summary>
    public int CardCount => Table.Bundle.Catalog?.CardsByOracleId.Count ?? 0;

    /// <summary>The unsupported cards of every seat added together; a card in two decks counts twice.</summary>
    public int UnsupportedCardCount => Decks.Sum(static deck => deck.UnsupportedCards.Length);

    /// <summary>The distinct requirement codes across every seat.</summary>
    public int RequirementGroupCount => Decks
        .SelectMany(static deck => deck.RequirementGroups)
        .Select(static group => group.Code)
        .Distinct(StringComparer.Ordinal)
        .Count();

    public int TableBlockerCount => Readiness.Blockers.Count(static blocker => blocker.Scope == PlaytestBlockerScopes.Table);

    public int DeckBlockerCount => Readiness.Blockers.Count(static blocker => blocker.Scope == PlaytestBlockerScopes.Deck);

    /// <summary>Prints the readiness and the counts only.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(CultureInfo.InvariantCulture, $"Ready = {Readiness.Ready}, UnsupportedCardCount = {UnsupportedCardCount}, RequirementGroupCount = {RequirementGroupCount}");
        return true;
    }
}

/// <summary>The Commander-legal catalog coverage report.</summary>
/// <param name="CardCount">The Commander-legal cards read.</param>
/// <param name="SupportedCardCount">How many of them the capability bundle supports.</param>
/// <param name="SupportStatusCounts">Every card counted by support status token.</param>
/// <param name="UnsupportedCards">The unsupported cards, in the stream's order.</param>
/// <param name="RequirementGroups">The rules library's grouping of <paramref name="UnsupportedCards"/>.</param>
/// <param name="CapabilityVersion">The capability version over every card read, as a bundle over them would carry.</param>
internal sealed record PlaytestCatalogCoverage(
    int CardCount,
    int SupportedCardCount,
    ImmutableSortedDictionary<string, long> SupportStatusCounts,
    ImmutableArray<CoverageCard> UnsupportedCards,
    ImmutableArray<CoverageGroup> RequirementGroups,
    string CapabilityVersion)
{
    /// <summary>
    /// True when none of the queried rows is unsupported. It says nothing about the catalog's
    /// completeness or Commander readiness.
    /// </summary>
    public bool Complete => UnsupportedCards.IsEmpty;

    /// <summary>Prints the counts only.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(CultureInfo.InvariantCulture, $"CardCount = {CardCount}, SupportedCardCount = {SupportedCardCount}, UnsupportedCardCount = {UnsupportedCards.Length}, RequirementGroupCount = {RequirementGroups.Length}");
        return true;
    }
}

/// <summary>
/// Builds both coverage reports. Requirements come from <see cref="CapabilityClassifier"/>,
/// grouping, ordering, and counts from <see cref="CoverageGrouping"/>; nothing here reads.
/// </summary>
internal static class PlaytestCoverageReports
{
    /// <summary>The support status token of a card the bundle does not know.</summary>
    public const string UnknownStatus = "unknown";

    /// <summary>The requirement source of a reason taken from the readiness report when the card has no snapshot.</summary>
    public const string UnsupportedReasonSource = "unsupported_reason";

    /// <summary>The requirement category of a support-status reason.</summary>
    public const string SupportStatusCategory = "support_status";

    /// <summary>The support status token the report and the grouping use.</summary>
    public static string StatusToken(SupportStatus? status) => status switch
    {
        SupportStatus.Supported => "supported",
        SupportStatus.Unsupported => "unsupported",
        null => UnknownStatus,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    /// <summary>
    /// The coverage of a prepared table. Each seat's unsupported cards are the cards its
    /// <c>unsupported_card_capabilities</c> blocker names, once each; a card's requirements come
    /// from its snapshot, or from the blocker's reasons when the table holds no snapshot of it.
    /// </summary>
    public static PlaytestTableCoverage ForTable(PlaytestPreparation.Prepared prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        var bundle = prepared.Table.Bundle;
        var snapshots = bundle.Catalog?.CardsByOracleId ?? ImmutableSortedDictionary<string, CatalogCardSnapshot>.Empty;
        var capabilities = bundle.Capabilities?.CardsByOracleId ?? ImmutableSortedDictionary<string, CardCapability>.Empty;

        var decks = prepared.Report.DeckResults
            .Select(deck =>
            {
                ImmutableArray<CoverageCard> cards =
                [
                    .. BlockerCards(deck).Select(card => TableCard(card.OracleCardId, card.Name, card.Reasons, snapshots, capabilities)),
                ];
                return new PlaytestDeckCoverage(deck, cards, CoverageGrouping.Group(cards));
            })
            .ToImmutableArray();
        return new PlaytestTableCoverage(prepared.Report, prepared.Table, decks);
    }

    /// <summary>The coverage card of one snapshot and its capability, with the requirements the snapshot implies.</summary>
    public static CoverageCard CatalogCard(CatalogCardSnapshot snapshot, CardCapability? capability)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new CoverageCard
        {
            OracleCardId = snapshot.OracleCardId,
            Name = snapshot.Name,
            SupportStatus = capability?.SupportStatus,
            TypeLine = snapshot.TypeLine,
            CardTypes = snapshot.CardTypes,
            Subtypes = snapshot.Subtypes,
            Reasons = capability?.UnsupportedReasons ?? [],
            Requirements = CapabilityClassifier.RequirementsFor(snapshot),
        };
    }

    /// <summary>The cards of a seat's unsupported-capability blockers, once each by Oracle card, in blocker order.</summary>
    private static IEnumerable<(string OracleCardId, string? Name, ImmutableArray<string> Reasons)> BlockerCards(PlaytestDeckReadiness deck)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var blocker in deck.Blockers)
        {
            if (!string.Equals(blocker.Code, PlaytestReadinessCodes.UnsupportedCardCapabilities, StringComparison.Ordinal) ||
                !blocker.Details.Entries.TryGetValue("cards", out var listed) ||
                listed is not RulesList list)
            {
                continue;
            }

            foreach (var item in list.Items)
            {
                if (item is not RulesMap card || Text(card, "oracle_card_id") is not { } id || !seen.Add(id))
                {
                    continue;
                }

                ImmutableArray<string> reasons = card.Entries.TryGetValue("reasons", out var value) && value is RulesList reasonList
                    ? [.. reasonList.Items.OfType<RulesText>().Select(static reason => reason.Value)]
                    : [];
                yield return (id, Text(card, "name"), reasons);
            }
        }
    }

    private static CoverageCard TableCard(
        string oracleCardId,
        string? name,
        ImmutableArray<string> reasons,
        ImmutableSortedDictionary<string, CatalogCardSnapshot> snapshots,
        ImmutableSortedDictionary<string, CardCapability> capabilities)
    {
        var capability = capabilities.GetValueOrDefault(oracleCardId);
        if (snapshots.TryGetValue(oracleCardId, out var snapshot))
        {
            return CatalogCard(snapshot, capability) with { Name = name ?? snapshot.Name, Reasons = reasons };
        }

        return new CoverageCard
        {
            OracleCardId = oracleCardId,
            Name = name,
            SupportStatus = capability?.SupportStatus,
            Reasons = reasons,
            Requirements = [.. reasons.Select(static reason => new CapabilityRequirement
            {
                Code = reason,
                Category = SupportStatusCategory,
                Confidence = "high",
                Source = UnsupportedReasonSource,
            })],
        };
    }

    private static string? Text(RulesMap map, string key) =>
        map.Entries.TryGetValue(key, out var value) && value is RulesText text ? text.Value : null;
}

/// <summary>
/// Accumulates the catalog report one card at a time, so only one batch of card facts is held:
/// each batch's decisions come from <see cref="ICardCapabilitySupport.Decide"/>, which decides
/// each card on its own facts, and only unsupported cards are kept as report cards. Every card's
/// recorded capability and, when granted, its tier are kept for the one capability version
/// <see cref="CapabilityBundle.VersionOf"/> computes at the end, as a bundle over the same cards
/// would.
/// </summary>
internal sealed class PlaytestCatalogCoverageBuilder(
    ICardCapabilitySupport capabilitySupport,
    int batchSize = PlaytestCatalogCoverageBuilder.DefaultBatchSize)
{
    public const int DefaultBatchSize = 500;

    private readonly List<CatalogCardFacts> _pending = [];
    private readonly ImmutableArray<CoverageCard>.Builder _unsupported = ImmutableArray.CreateBuilder<CoverageCard>();
    private readonly SortedDictionary<string, long> _statusCounts = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, CardCapability> _capabilities = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, string> _tiers = new(StringComparer.Ordinal);
    private int _cardCount;
    private int _supportedCount;

    /// <summary>Adds one card, in stream order.</summary>
    public void Add(CatalogCardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        _pending.Add(facts);
        if (_pending.Count >= batchSize)
        {
            Flush();
        }
    }

    public PlaytestCatalogCoverage Build()
    {
        Flush();
        ImmutableArray<CoverageCard> unsupported = _unsupported.ToImmutable();
        return new PlaytestCatalogCoverage(
            _cardCount,
            _supportedCount,
            _statusCounts.ToImmutableSortedDictionary(StringComparer.Ordinal),
            unsupported,
            CoverageGrouping.Group(unsupported),
            CapabilityBundle.VersionOf(
                _capabilities,
                _capabilities.Where(static pair => pair.Value.SupportStatus != SupportStatus.Supported).Select(static pair => pair.Key),
                _tiers));
    }

    private void Flush()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        var decisions = capabilitySupport.Decide(_pending);
        for (var index = 0; index < _pending.Count; index++)
        {
            var decision = decisions[index];
            var capability = decision.Capability;
            _capabilities[capability.OracleCardId] = capability;
            if (decision.Granted)
            {
                _tiers[capability.OracleCardId] = decision.Assessment.Tier!;
            }
            else
            {
                _tiers.Remove(capability.OracleCardId);
            }

            var status = capability.SupportStatus;
            var token = PlaytestCoverageReports.StatusToken(status);
            _statusCounts[token] = _statusCounts.GetValueOrDefault(token) + 1;
            _cardCount++;
            if (status == SupportStatus.Supported)
            {
                _supportedCount++;
            }
            else
            {
                _unsupported.Add(PlaytestCoverageReports.CatalogCard(CardSnapshotNormalizer.Normalize(_pending[index]), capability));
            }
        }

        _pending.Clear();
    }
}
