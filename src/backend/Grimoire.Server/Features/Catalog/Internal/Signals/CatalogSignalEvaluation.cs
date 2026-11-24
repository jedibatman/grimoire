using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.Signals;

/// <summary>
/// An evaluator's result. Every field is nullable because the runner validates the result
/// before trusting it.
/// </summary>
internal sealed record CatalogSignalEvaluation(
    string? Decision,
    IReadOnlyList<string?>? SignalKeys,
    string? ReasonSummary,
    string? ErrorSummary,
    DateTimeOffset? ObservedBulkUpdatedAt,
    long? ObservedBulkSize,
    DateTimeOffset? ObservedSetsUpdatedAt,
    IReadOnlyList<string?>? ObservedSetCodes,
    DateTimeOffset? EvaluatedAt)
{
    public const string InvalidResultReason = "Smart-signal evaluation returned an invalid result.";
    public const string RaisedReason = "Smart-signal evaluation raised unexpectedly.";

    /// <summary>A <c>skip</c> with no observations.</summary>
    public static CatalogSignalEvaluation Skip(DateTimeOffset now, string reason) =>
        new(CatalogSignalDecisions.Skip, [], CatalogSignalText.BoundReason(reason), null, null, null, null, [], now);

    /// <summary>A <c>failed</c> result.</summary>
    public static CatalogSignalEvaluation Failed(
        DateTimeOffset now,
        string reason,
        string? error,
        DateTimeOffset? observedBulkUpdatedAt = null,
        long? observedBulkSize = null) =>
        new(
            CatalogSignalDecisions.Failed,
            [],
            CatalogSignalText.BoundReason(reason),
            CatalogSignalText.BoundError(error),
            observedBulkUpdatedAt,
            observedBulkSize,
            null,
            [],
            now);

    /// <summary>
    /// The first problem, in a fixed check order, or <see langword="null"/> when the result
    /// may be persisted.
    /// <c>reuse</c> is never a valid evaluator decision; only the enqueue conflict makes one.
    /// </summary>
    public string? Problem()
    {
        if (Decision is not (CatalogSignalDecisions.Queue or CatalogSignalDecisions.Skip or CatalogSignalDecisions.Failed))
        {
            return "decision must be queue, skip, or failed";
        }

        if (ReasonSummary is null || CatalogText.IsBlank(ReasonSummary))
        {
            return "reason_summary must be a non-empty string";
        }

        if (SignalKeys is not null && SignalKeys.Any(static key => key is null))
        {
            return "signal_keys must be a list of strings";
        }

        if (ObservedSetCodes is not null && ObservedSetCodes.Any(static code => code is null))
        {
            return "observed_set_codes must be a list of strings";
        }

        return EvaluatedAt is null ? "evaluated_at must be a DateTime" : null;
    }
}
