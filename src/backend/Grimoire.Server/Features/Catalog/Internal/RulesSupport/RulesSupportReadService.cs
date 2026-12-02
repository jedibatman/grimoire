using System.Collections.Immutable;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>The outcome of a rules support route read, which each transport answers in its own shape.</summary>
internal abstract record RulesSupportAnswer<T>
{
    private RulesSupportAnswer()
    {
    }

    public sealed record Found(T Value) : RulesSupportAnswer<T>;

    /// <summary>No MTG Oracle card has the identifier.</summary>
    public sealed record CardNotFound : RulesSupportAnswer<T>;

    /// <summary>The catalog cannot be read, in <paramref name="State"/> for <paramref name="Reason"/>.</summary>
    public sealed record CatalogUnavailable(CatalogState State, string Reason) : RulesSupportAnswer<T>;

    /// <summary>Rules support is unavailable for <paramref name="Reason"/> (<see cref="RulesSupportUnavailableReasons"/>).</summary>
    public sealed record SupportUnavailable(string Reason) : RulesSupportAnswer<T>;
}

/// <summary>
/// A bound format card list read: a known <see cref="RulesSupportListStatuses"/> status, an
/// optional blocker key that applies only to <c>not_supported</c>, and a one-based page.
/// </summary>
internal sealed record RulesSupportCardListRequest(string Status, string? Blocker, int Page)
{
    /// <summary>Cards per page.</summary>
    public const int PageSize = 20;

    /// <summary>The 64-bit offset of <see cref="Page"/>; it never overflows.</summary>
    public long Offset => ((long)Page - 1) * PageSize;
}

/// <summary>
/// The one rules support read both catalog transports call (report-engine-coverage design
/// Decision 6). The routes have already checked scope, catalog readiness, and their parameters,
/// so a format key here is one of <see cref="LegalityProductRule.Formats"/>. The card read uses
/// <see cref="CardRulesSupportReader"/> and never waits for the snapshot; the format reads await
/// the shared snapshot through <see cref="IRulesSupportReads"/>, which checks manifest
/// availability first. Every success carries the manifest header's parser version and grammar
/// digest and the catalog data date, in the reader's locale; on the format reads that date is the
/// snapshot's, so the counts and the date agree. Nothing here logs.
/// </summary>
internal sealed class RulesSupportReadService(
    ICatalogSupportManifest manifest,
    CardRulesSupportReader cards,
    IRulesSupportReads snapshots)
{
    /// <summary>The blockers of each group the overview shows per format.</summary>
    public const int TopBlockerCount = 5;

    public async Task<RulesSupportAnswer<CatalogCardRulesSupportResponse>> GetCardAsync(
        Guid oracleCardId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        return await cards.ReadAsync(oracleCardId, cancellationToken) switch
        {
            CardRulesSupportResult.Found found => new RulesSupportAnswer<CatalogCardRulesSupportResponse>.Found(
                new CatalogCardRulesSupportResponse(Card(found.Support, Provenance(found.CatalogDataAsOf, displayLocale)))),
            CardRulesSupportResult.NotFound => new RulesSupportAnswer<CatalogCardRulesSupportResponse>.CardNotFound(),
            CardRulesSupportResult.CatalogUnavailable unavailable =>
                new RulesSupportAnswer<CatalogCardRulesSupportResponse>.CatalogUnavailable(unavailable.State, unavailable.Reason),
            CardRulesSupportResult.SupportUnavailable unavailable =>
                new RulesSupportAnswer<CatalogCardRulesSupportResponse>.SupportUnavailable(unavailable.Reason),
            var other => throw new InvalidOperationException($"Unknown card read {other.GetType().Name}."),
        };
    }

    public Task<RulesSupportAnswer<CatalogRulesSupportFormatsResponse>> GetFormatsAsync(
        string displayLocale,
        CancellationToken cancellationToken)
    {
        return FromSnapshotAsync(
            snapshot => new CatalogRulesSupportFormatsResponse(new CatalogRulesSupportFormats(
                Provenance(snapshot.CatalogDataAsOf, displayLocale),
                [
                    .. snapshot.Formats.Select(static format => new CatalogRulesSupportFormatSummary(
                        format.Counts.Key,
                        format.Counts.Label,
                        format.Counts.LegalCards,
                        format.Counts.CoveredCards,
                        format.Counts.VerifiedCards,
                        format.Counts.NotSupportedCards,
                        format.Counts.StaleCards,
                        format.Counts.NotAssessedCards,
                        Ranked(format.CapabilityBlockers.Take(TopBlockerCount)),
                        Ranked(format.OtherBlockers.Take(TopBlockerCount)))),
                ])),
            cancellationToken);
    }

    /// <param name="format">A key of <see cref="LegalityProductRule.Formats"/>.</param>
    public Task<RulesSupportAnswer<CatalogRulesSupportFormatResponse>> GetFormatAsync(
        string format,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        return FromSnapshotAsync(
            snapshot =>
            {
                var read = FormatOf(snapshot, format);
                var counts = read.Counts;
                return new CatalogRulesSupportFormatResponse(new CatalogRulesSupportFormat(
                    Provenance(snapshot.CatalogDataAsOf, displayLocale),
                    new CatalogRulesSupportFormatCounts(
                        counts.Key,
                        counts.Label,
                        counts.LegalCards,
                        counts.CoveredCards,
                        counts.VerifiedCards,
                        counts.NotSupportedCards,
                        counts.StaleCards,
                        counts.NotAssessedCards),
                    Ranked(read.CapabilityBlockers),
                    Ranked(read.OtherBlockers)));
            },
            cancellationToken);
    }

    /// <param name="format">A key of <see cref="LegalityProductRule.Formats"/>.</param>
    /// <param name="request">The bound status, blocker, and page.</param>
    public Task<RulesSupportAnswer<CatalogRulesSupportCardListResponse>> ListCardsAsync(
        string format,
        RulesSupportCardListRequest request,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FromSnapshotAsync(
            snapshot =>
            {
                var cards = FormatOf(snapshot, format).List(request.Status);
                IReadOnlyList<RulesSupportSnapshotCard> matching = request.Blocker is { } blocker
                    ? [.. cards.Where(card => card.BlockerKeys.BinarySearch(blocker, StringComparer.Ordinal) >= 0)]
                    : cards;
                var total = matching.Count;
                var totalPages = Math.Max((total + RulesSupportCardListRequest.PageSize - 1) / RulesSupportCardListRequest.PageSize, 1);
                var hasMore = request.Page < totalPages && total > 0;
                var page = matching.Skip((int)Math.Min(request.Offset, total)).Take(RulesSupportCardListRequest.PageSize);

                return new CatalogRulesSupportCardListResponse(
                    [
                        .. page.Select(static card => new CatalogRulesSupportListedCard(
                            Guid.Parse(card.OracleCardId),
                            card.Name,
                            Tier(card.Tier),
                            Assessment(card.Assessment),
                            [.. card.FirstBlockers.Select(Blocker)])),
                    ],
                    new CatalogRulesSupportCardListMeta(
                        request.Page,
                        RulesSupportCardListRequest.PageSize,
                        total,
                        totalPages,
                        hasMore,
                        hasMore ? request.Page + 1 : null,
                        Provenance(snapshot.CatalogDataAsOf, displayLocale)));
            },
            cancellationToken);
    }

    private async Task<RulesSupportAnswer<T>> FromSnapshotAsync<T>(
        Func<RulesSupportSnapshot, T> present,
        CancellationToken cancellationToken)
    {
        return await snapshots.GetAsync(cancellationToken) switch
        {
            RulesSupportRead.Ready ready => new RulesSupportAnswer<T>.Found(present(ready.Snapshot)),
            RulesSupportRead.CatalogUnavailable unavailable => new RulesSupportAnswer<T>.CatalogUnavailable(unavailable.State, unavailable.Reason),
            RulesSupportRead.SupportUnavailable unavailable => new RulesSupportAnswer<T>.SupportUnavailable(unavailable.Reason),
            var other => throw new InvalidOperationException($"Unknown snapshot read {other.GetType().Name}."),
        };
    }

    private static RulesSupportFormat FormatOf(RulesSupportSnapshot snapshot, string format) =>
        snapshot.Format(format) ?? throw new InvalidOperationException("The route binds only known format keys.");

    /// <summary>The provenance of a read: the manifest header the decisions were made against, and the catalog data date.</summary>
    private CatalogRulesSupportProvenance Provenance(DateTimeOffset? catalogDataAsOf, string displayLocale)
    {
        var header = manifest.Manifest.Header
            ?? throw new InvalidOperationException("An available support manifest has a header.");
        return new CatalogRulesSupportProvenance(
            header.ParserVersion,
            header.GrammarDigest,
            catalogDataAsOf,
            DateDisplayProductRule.Format(
                catalogDataAsOf is { } asOf ? DateOnly.FromDateTime(asOf.UtcDateTime) : null,
                displayLocale));
    }

    private static CatalogCardRulesSupport Card(CardRulesSupport support, CatalogRulesSupportProvenance provenance) => new()
    {
        OracleCardId = Guid.Parse(support.OracleCardId),
        Name = support.Name,
        Tier = Tier(support.Tier),
        Assessment = Assessment(support.Assessment),
        NotAssessedReason = support.NotAssessedReason switch
        {
            null => null,
            RulesSupportNotAssessedReasons.NotCommanderLegal => CatalogRulesSupportNotAssessedReason.NotCommanderLegal,
            RulesSupportNotAssessedReasons.NotInSeed => CatalogRulesSupportNotAssessedReason.NotInSeed,
            var other => throw Unknown("not-assessed reason", other),
        },
        Outcome = support.Outcome switch
        {
            null => null,
            RulesSupportOutcomes.Complete => CatalogRulesSupportOutcome.Complete,
            RulesSupportOutcomes.Partial => CatalogRulesSupportOutcome.Partial,
            RulesSupportOutcomes.Failed => CatalogRulesSupportOutcome.Failed,
            var other => throw Unknown("outcome", other),
        },
        CatalogBlocker = support.CatalogBlocker is { } blocker ? new CatalogRulesSupportCode(blocker.Code, blocker.Label) : null,
        TierReasons = [.. support.TierReasons.Select(static reason => new CatalogRulesSupportTierReason(reason.Code, reason.Label, reason.Detail))],
        Blockers = [.. support.Blockers.Select(Blocker)],
        Faces =
        [
            .. support.Faces.Select(static face => new CatalogRulesSupportFace(
                face.Index,
                face.Name,
                [
                    .. face.Reasons.Select(static reason => new CatalogRulesSupportFaceReason(
                        reason.Code,
                        reason.Label,
                        reason.Capability,
                        reason.CapabilityLabel,
                        reason.Detail,
                        reason.Start,
                        reason.End,
                        reason.Excerpt)),
                ])),
        ],
        Provenance = provenance,
    };

    private static CatalogRulesSupportBlocker Blocker(RulesSupportBlocker blocker) =>
        new(blocker.Key, Kind(blocker.Kind), blocker.Code, blocker.Label, Rules(blocker.Rules));

    private static CatalogRulesSupportRankedBlocker[] Ranked(IEnumerable<RulesSupportRankedBlocker> blockers) =>
    [
        .. blockers.Select(static ranked => new CatalogRulesSupportRankedBlocker(
            ranked.Blocker.Key,
            Kind(ranked.Blocker.Kind),
            ranked.Blocker.Code,
            ranked.Blocker.Label,
            Rules(ranked.Blocker.Rules),
            ranked.Cards)),
    ];

    private static string[] Rules(ImmutableArray<string> rules) => rules.IsDefault ? [] : [.. rules];

    private static CatalogRulesSupportTier Tier(string tier) => tier switch
    {
        RulesSupportTiers.Verified => CatalogRulesSupportTier.Verified,
        RulesSupportTiers.Covered => CatalogRulesSupportTier.Covered,
        RulesSupportTiers.NotSupported => CatalogRulesSupportTier.NotSupported,
        _ => throw Unknown("tier", tier),
    };

    private static CatalogRulesSupportAssessment Assessment(string assessment) => assessment switch
    {
        RulesSupportAssessments.Current => CatalogRulesSupportAssessment.Current,
        RulesSupportAssessments.Stale => CatalogRulesSupportAssessment.Stale,
        RulesSupportAssessments.NotAssessed => CatalogRulesSupportAssessment.NotAssessed,
        _ => throw Unknown("assessment", assessment),
    };

    private static CatalogRulesSupportBlockerKind Kind(string kind) => kind switch
    {
        RulesSupportBlockerKinds.Capability => CatalogRulesSupportBlockerKind.Capability,
        RulesSupportBlockerKinds.Keyword => CatalogRulesSupportBlockerKind.Keyword,
        RulesSupportBlockerKinds.Production => CatalogRulesSupportBlockerKind.Production,
        RulesSupportBlockerKinds.Characteristic => CatalogRulesSupportBlockerKind.Characteristic,
        RulesSupportBlockerKinds.Catalog => CatalogRulesSupportBlockerKind.Catalog,
        RulesSupportBlockerKinds.Reason => CatalogRulesSupportBlockerKind.Reason,
        _ => throw Unknown("blocker kind", kind),
    };

    private static InvalidOperationException Unknown(string what, string token) =>
        new($"Unknown rules support {what} token {token}.");
}
