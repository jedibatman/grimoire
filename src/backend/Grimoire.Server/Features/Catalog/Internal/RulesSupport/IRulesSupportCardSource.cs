using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>
/// A completed catalog import as the snapshot keys it: its identifier and the values
/// <c>CatalogImportAuditReads.LatestSuccessful</c> orders completed imports by.
/// </summary>
internal sealed record RulesSupportImport(Guid Id, DateTime? FinishedAt, DateTime InsertedAt)
{
    /// <summary>
    /// The completion order of two imports, as <c>LatestSuccessful</c> ranks them: a completed
    /// import without a finish time ranks latest (PostgreSQL sorts its null first in descending
    /// order), then the later finish time, then the later insert time, then the identifier. No
    /// import (a catalog with no completed import) ranks before every import.
    /// </summary>
    public static int Compare(RulesSupportImport? left, RulesSupportImport? right)
    {
        if (left is null || right is null)
        {
            return (left is not null).CompareTo(right is not null);
        }

        if (left.Id == right.Id)
        {
            return 0;
        }

        var unfinished = (left.FinishedAt is null).CompareTo(right.FinishedAt is null);
        if (unfinished != 0)
        {
            return unfinished;
        }

        var finished = Nullable.Compare(left.FinishedAt, right.FinishedAt);
        if (finished != 0)
        {
            return finished;
        }

        var inserted = left.InsertedAt.CompareTo(right.InsertedAt);
        return inserted != 0 ? inserted : left.Id.CompareTo(right.Id);
    }
}

/// <summary>What a rules support read observes before it consults the snapshot.</summary>
internal abstract record RulesSupportObservation
{
    private RulesSupportObservation()
    {
    }

    /// <summary>
    /// The catalog may be read in <paramref name="State"/> (available or not ready), and its
    /// latest completed import is <paramref name="Import"/>, or none.
    /// </summary>
    public sealed record Observed(CatalogState State, RulesSupportImport? Import) : RulesSupportObservation;

    /// <summary>The catalog cannot be read, in <paramref name="State"/> for <paramref name="Reason"/>.</summary>
    public sealed record Unavailable(CatalogState State, string Reason) : RulesSupportObservation;
}

/// <summary>The outcome of one facts stream that did not throw.</summary>
internal abstract record RulesSupportCardsRead
{
    private RulesSupportCardsRead()
    {
    }

    /// <summary>Every card legal in at least one format was visited.</summary>
    public sealed record Completed(int Cards) : RulesSupportCardsRead;

    /// <summary>Readiness refused the read before it started, in <paramref name="State"/> for <paramref name="Reason"/>.</summary>
    public sealed record Unavailable(CatalogState State, string Reason) : RulesSupportCardsRead;
}

/// <summary>Receives one facts stream: the import its transaction read, then each card.</summary>
internal interface IRulesSupportCardSink
{
    /// <summary>
    /// The latest completed import the stream's transaction read, or null when there is none,
    /// and the catalog data time it dates the cards with. Called once, before any card.
    /// </summary>
    void Begin(RulesSupportImport? import, DateTimeOffset? catalogDataAsOf);

    /// <summary>One card, with its stored legalities.</summary>
    void Add(DeckCatalogCardFacts facts);
}

/// <summary>
/// The catalog reads the format snapshot depends on (report-engine-coverage design Decision 5):
/// the latest completed import, for the serve check, and the facts stream a build reads. The
/// lifecycle reads them only through this seam, so tests can drive it without a database.
/// </summary>
internal interface IRulesSupportCardSource
{
    /// <summary>
    /// Catalog readiness, then the latest completed import in one read. A privilege denial
    /// invalidates readiness and answers as unavailable.
    /// </summary>
    Task<RulesSupportObservation> ObserveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// In one read-only <c>REPEATABLE READ</c> transaction, the latest completed import, then
    /// every MTG Oracle card legal or restricted in at least one of the thirteen formats, to
    /// <paramref name="sink"/>. A database failure, a privilege denial included, propagates.
    /// </summary>
    Task<RulesSupportCardsRead> ReadAsync(IRulesSupportCardSink sink, CancellationToken cancellationToken);
}
