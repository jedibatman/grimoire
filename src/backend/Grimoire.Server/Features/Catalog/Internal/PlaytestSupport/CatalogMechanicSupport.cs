using System.Collections.Frozen;
using System.Collections.Immutable;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;

namespace Grimoire.Server.Features.Catalog.Internal.PlaytestSupport;

/// <summary>
/// <see cref="ICatalogMechanicSupport"/> over the embedded capability taxonomy, the card rules
/// support snapshot (<see cref="IRulesSupportReads"/>), and the catalog list's keyword browse
/// (add-mechanic-glossary design Decisions 7 and 10). It computes no support data of its own: it
/// counts the snapshot's per-card keywords, Commander legality, and granted decisions.
/// </summary>
internal sealed class CatalogMechanicSupport(
    ICatalogReadiness readiness,
    IRulesSupportReads supportReads,
    CatalogReadService catalogReads) : ICatalogMechanicSupport
{
    /// <summary>The only format counted: the support manifest covers Commander-legal cards only.</summary>
    internal const string CommanderFormat = "commander";

    private static readonly Lazy<ImmutableArray<CatalogCapabilityPresence>> Presence = new(static () =>
    [
        .. CapabilityTaxonomy.Embedded.Ordered.Select(static capability =>
            new CatalogCapabilityPresence(capability.Id, capability.Present, capability.Rules)),
    ]);

    private KeywordIndex? _index;

    public IReadOnlyList<CatalogCapabilityPresence> CapabilityPresence() => Presence.Value;

    public async Task<CatalogKeywordCoverageResult> KeywordCoverageAsync(
        IReadOnlyList<IReadOnlyCollection<string>> keywordSets,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keywordSets);
        var keySets = keywordSets
            .Select(static set => CatalogKeywords.Normalize(set ?? throw new ArgumentException("A keyword set is null.", nameof(keywordSets))))
            .ToArray();

        // IRulesSupportReads refuses only an absent or incompatible catalog, so readiness first.
        var observed = await readiness.GetAsync(cancellationToken);
        if (observed.State != CatalogState.Available)
        {
            return new CatalogKeywordCoverageResult.Unavailable(observed.Reason);
        }

        return await supportReads.GetAsync(cancellationToken) switch
        {
            RulesSupportRead.Ready ready => new CatalogKeywordCoverageResult.Available([.. keySets.Select(IndexOf(ready.Snapshot).Coverage)]),
            RulesSupportRead.CatalogUnavailable unavailable => new CatalogKeywordCoverageResult.Unavailable(unavailable.Reason),
            RulesSupportRead.SupportUnavailable unavailable => new CatalogKeywordCoverageResult.Unavailable(unavailable.Reason),
            var other => throw new InvalidOperationException($"Unknown rules support read {other.GetType().Name}."),
        };
    }

    public async Task<CatalogKeywordCardsResult> KeywordCardsAsync(
        IReadOnlyCollection<string> keywords,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keywords);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, ICatalogMechanicSupport.MaximumKeywordCards);
        var keys = CatalogKeywords.Normalize(keywords);

        var observed = await readiness.GetAsync(cancellationToken);
        if (observed.State != CatalogState.Available)
        {
            return new CatalogKeywordCardsResult.Unavailable(observed.State);
        }

        if (keys.Length == 0)
        {
            return new CatalogKeywordCardsResult.Available(0, []);
        }

        try
        {
            var (total, cards) = await catalogReads.KeywordBrowseAsync(keys, limit, cancellationToken);
            return new CatalogKeywordCardsResult.Available(
                CatalogReadService.ClampToInt32(total),
                [.. cards.Select(static card => new CatalogKeywordCard(card.Id, card.Name, card.TypeLine, card.ManaCost, card.ThumbnailUri))]);
        }
        catch (CatalogReadUnavailableException unavailable)
        {
            // A privilege revoked after readiness passed; the read already invalidated readiness.
            return new CatalogKeywordCardsResult.Unavailable(unavailable.State);
        }
    }

    /// <summary>The snapshot's Commander-legal cards by keyword-equality key, built once per snapshot.</summary>
    private KeywordIndex IndexOf(RulesSupportSnapshot snapshot)
    {
        var index = Volatile.Read(ref _index);
        if (index is null || !ReferenceEquals(index.Snapshot, snapshot))
        {
            index = KeywordIndex.Build(snapshot);
            Volatile.Write(ref _index, index);
        }

        return index;
    }

    private sealed class KeywordIndex
    {
        private KeywordIndex(RulesSupportSnapshot snapshot, FrozenDictionary<string, ImmutableArray<RulesSupportSnapshotCard>> cards)
        {
            Snapshot = snapshot;
            Cards = cards;
        }

        public RulesSupportSnapshot Snapshot { get; }

        private FrozenDictionary<string, ImmutableArray<RulesSupportSnapshotCard>> Cards { get; }

        public static KeywordIndex Build(RulesSupportSnapshot snapshot)
        {
            var byKey = new Dictionary<string, List<RulesSupportSnapshotCard>>(StringComparer.Ordinal);
            foreach (var card in snapshot.Cards.Values)
            {
                if (!card.LegalFormats.Contains(CommanderFormat, StringComparer.Ordinal))
                {
                    continue;
                }

                // A card holding two spellings of one key is listed under it once.
                foreach (var key in card.Keywords.Select(CatalogKeywords.Key).Distinct(StringComparer.Ordinal))
                {
                    if (!byKey.TryGetValue(key, out var list))
                    {
                        byKey[key] = list = [];
                    }

                    list.Add(card);
                }
            }

            return new KeywordIndex(
                snapshot,
                byKey.ToFrozenDictionary(static entry => entry.Key, static entry => entry.Value.ToImmutableArray(), StringComparer.Ordinal));
        }

        /// <summary>The union of the cards under <paramref name="keys"/>, each counted once.</summary>
        public CatalogKeywordCoverage Coverage(string[] keys)
        {
            var cards = new HashSet<RulesSupportSnapshotCard>();
            foreach (var key in keys)
            {
                if (Cards.TryGetValue(key, out var listed))
                {
                    cards.UnionWith(listed);
                }
            }

            return new CatalogKeywordCoverage(cards.Count(static card => card.Granted), cards.Count);
        }
    }
}
