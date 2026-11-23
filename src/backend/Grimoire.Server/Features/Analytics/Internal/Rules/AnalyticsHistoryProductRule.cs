using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>One stored snapshot header: its identity, date, update time, aggregates, and source.</summary>
internal sealed record AnalyticsSnapshotHeader(
    Guid Id,
    DateOnly SnapshotDate,
    DateTimeOffset UpdatedAt,
    AnalyticsSnapshotHeaderValues Values,
    string CaptureSource);

/// <summary>
/// Phoenix <c>Analytics.list_recent_history/2</c>, <c>latest_snapshot/1</c>, and
/// <c>prior_snapshot/2</c> (migrate-analytics design Decision 8) over headers already read:
/// newest first by <c>snapshot_date</c>, then <c>updated_at</c>, then <c>id</c>, all
/// descending, where <c>id</c> compares as PostgreSQL's <c>uuid</c> does (its 16 bytes in
/// text order, as <see cref="ComparePostgreSqlUuid"/>).
/// </summary>
internal sealed class AnalyticsHistoryProductRule : IProductRule
{
    /// <summary>The dashboard's history window.</summary>
    public const int HistoryLimit = 30;

    /// <summary>Newest first: date, update time, and id, each descending.</summary>
    public static IComparer<AnalyticsSnapshotHeader> NewestFirst { get; } = Comparer<AnalyticsSnapshotHeader>.Create(CompareNewestFirst);

    /// <summary>The headers newest first.</summary>
    public static IReadOnlyList<AnalyticsSnapshotHeader> OrderNewestFirst(IEnumerable<AnalyticsSnapshotHeader> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        return [.. headers.Order(NewestFirst)];
    }

    /// <summary>The <paramref name="limit"/> newest headers, returned oldest first.</summary>
    public static IReadOnlyList<AnalyticsSnapshotHeader> Window(IEnumerable<AnalyticsSnapshotHeader> headers, int limit = HistoryLimit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        return [.. OrderNewestFirst(headers).Take(limit).Reverse()];
    }

    /// <summary>The newest header, or none.</summary>
    public static AnalyticsSnapshotHeader? Latest(IEnumerable<AnalyticsSnapshotHeader> headers)
    {
        var ordered = OrderNewestFirst(headers);
        return ordered.Count > 0 ? ordered[0] : null;
    }

    /// <summary>The newest header dated strictly before <paramref name="latest"/>, or none.</summary>
    public static AnalyticsSnapshotHeader? Prior(IEnumerable<AnalyticsSnapshotHeader> headers, AnalyticsSnapshotHeader latest)
    {
        ArgumentNullException.ThrowIfNull(latest);
        return OrderNewestFirst(headers).FirstOrDefault(header => header.SnapshotDate < latest.SnapshotDate);
    }

    /// <summary>
    /// PostgreSQL <c>uuid_cmp</c>: <c>memcmp</c> of the 16 bytes in RFC 4122 order, the
    /// order of their lowercase text. <see cref="Guid.CompareTo(Guid)"/> is not documented to
    /// follow it, so the port compares big-endian bytes itself.
    /// </summary>
    public static int ComparePostgreSqlUuid(Guid left, Guid right)
    {
        Span<byte> leftBytes = stackalloc byte[16];
        Span<byte> rightBytes = stackalloc byte[16];
        _ = left.TryWriteBytes(leftBytes, bigEndian: true, out _);
        _ = right.TryWriteBytes(rightBytes, bigEndian: true, out _);
        return leftBytes.SequenceCompareTo(rightBytes);
    }

    private static int CompareNewestFirst(AnalyticsSnapshotHeader? left, AnalyticsSnapshotHeader? right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var byDate = right.SnapshotDate.CompareTo(left.SnapshotDate);
        if (byDate != 0)
        {
            return byDate;
        }

        var byUpdate = right.UpdatedAt.CompareTo(left.UpdatedAt);
        return byUpdate != 0 ? byUpdate : ComparePostgreSqlUuid(right.Id, left.Id);
    }
}
