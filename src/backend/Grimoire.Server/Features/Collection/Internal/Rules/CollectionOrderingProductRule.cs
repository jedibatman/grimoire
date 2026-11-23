using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Collection.Internal.Rules;

/// <summary>The fields a value-ordered group sorts by.</summary>
internal readonly record struct CollectionOrderKey(
    decimal? EstimatedValueUsd,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    string Finish,
    string Condition,
    string? Notes);

/// <summary>
/// The browser's <c>value_desc</c> order, Phoenix <c>sort_grouped_card_summaries/2</c>
/// (migrate-collection design Decision 4). The default order is SQL, under the database
/// collation; this one sorts in memory after valuation, stably over the default order:
/// priced values descending by decimal value, unavailable values last, and ties by
/// <c>identity_sort_key/1</c>, compared as Erlang terms (strings in UTF-8 byte order).
/// </summary>
internal sealed class CollectionOrderingProductRule : IProductRule
{
    /// <summary>Sorts <paramref name="groups"/> by value, keeping the given order among equals.</summary>
    public static IReadOnlyList<T> OrderByValueDescending<T>(IEnumerable<T> groups, Func<T, CollectionOrderKey> key)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(key);

        // OrderBy is a stable sort, as Elixir's Enum.sort/2 merge sort is.
        return [.. groups.OrderBy(key, Comparer<CollectionOrderKey>.Create(CompareValueDescending))];
    }

    /// <summary><c>value_desc_before?/2</c> as a comparison.</summary>
    public static int CompareValueDescending(CollectionOrderKey left, CollectionOrderKey right)
    {
        var byValue = (left.EstimatedValueUsd, right.EstimatedValueUsd) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            ({ } l, { } r) => r.CompareTo(l)
        };

        return byValue != 0 ? byValue : CompareIdentity(left, right);
    }

    /// <summary>
    /// <c>identity_sort_key/1</c>: the Elixir-downcased name, set code and collector number
    /// with no value as the empty string, the finish and condition tokens, then notes as
    /// <c>{0, downcased}</c> or, with no value, <c>{1, ""}</c>, so present notes sort first.
    /// </summary>
    public static int CompareIdentity(CollectionOrderKey left, CollectionOrderKey right)
    {
        var compared = Binary(ElixirCaseMapping.Downcase(left.Name), ElixirCaseMapping.Downcase(right.Name));
        if (compared == 0)
        {
            compared = Binary(left.SetCode ?? string.Empty, right.SetCode ?? string.Empty);
        }

        if (compared == 0)
        {
            compared = Binary(left.CollectorNumber ?? string.Empty, right.CollectorNumber ?? string.Empty);
        }

        if (compared == 0)
        {
            compared = Binary(left.Finish, right.Finish);
        }

        if (compared == 0)
        {
            compared = Binary(left.Condition, right.Condition);
        }

        if (compared == 0)
        {
            compared = (left.Notes is null).CompareTo(right.Notes is null);
        }

        if (compared == 0 && left.Notes is not null)
        {
            compared = Binary(ElixirCaseMapping.Downcase(left.Notes), ElixirCaseMapping.Downcase(right.Notes!));
        }

        return compared;
    }

    private static int Binary(string left, string right) => ElixirCaseMapping.CompareBinary(left, right);
}

/// <summary>One copy of a group as the resize reads it.</summary>
internal readonly record struct CollectionCopy(Guid Id, DateTime InsertedAt);

/// <summary>Which copies an update keeps, deletes, and adds.</summary>
internal sealed record CollectionResizePlan(
    IReadOnlyList<Guid> Keep,
    IReadOnlyList<Guid> Drop,
    int AdditionalCount);

/// <summary>
/// The representative and resizing rules (the Deterministic Representative Copy And Group
/// Resizing requirement), from Phoenix <c>replace_group_rows/3</c>, <c>rows_to_keep/3</c>,
/// and <c>insert_card_copies/1</c>.
/// </summary>
internal sealed class CollectionResizingProductRule : IProductRule
{
    /// <summary>
    /// The copies in insertion order, then identifier order. Phoenix re-sorts with
    /// <c>Enum.sort_by(&amp;{&amp;1.inserted_at, &amp;1.id})</c>, which compares
    /// <c>DateTime</c> structs field by field (day of month before month and year); the
    /// requirement orders by insertion time, so the target orders chronologically.
    /// </summary>
    public static IReadOnlyList<CollectionCopy> Order(IEnumerable<CollectionCopy> copies)
    {
        ArgumentNullException.ThrowIfNull(copies);

        return [.. copies.OrderBy(static copy => copy.InsertedAt).ThenBy(static copy => IdText(copy.Id), StringComparer.Ordinal)];
    }

    /// <summary>
    /// Keeps the addressed copy plus the oldest others up to <paramref name="targetCount"/>,
    /// deletes the rest, and adds copies for any increase.
    /// </summary>
    public static CollectionResizePlan Plan(IReadOnlyList<CollectionCopy> copies, Guid addressedId, int targetCount)
    {
        ArgumentNullException.ThrowIfNull(copies);

        var ordered = Order(copies);
        var target = Math.Max(targetCount, 1);
        IEnumerable<CollectionCopy> keep;
        if (!ordered.Any(copy => copy.Id == addressedId))
        {
            keep = ordered.Take(Math.Min(ordered.Count, target));
        }
        else if (target <= 1)
        {
            keep = ordered.Where(copy => copy.Id == addressedId);
        }
        else
        {
            var others = ordered.Where(copy => copy.Id != addressedId).Take(target - 1);
            keep = Order(others.Append(ordered.First(copy => copy.Id == addressedId)));
        }

        var keepIds = keep.Select(static copy => copy.Id).ToArray();
        var keepSet = keepIds.ToHashSet();
        return new CollectionResizePlan(
            keepIds,
            [.. ordered.Where(copy => !keepSet.Contains(copy.Id)).Select(static copy => copy.Id)],
            Math.Max(target - ordered.Count, 0));
    }

    /// <summary>
    /// The lowest identifier in lowercase text order: a create's representative
    /// (<c>Enum.min/1</c> over the new ids) and a list group's (<c>MIN(id::text)</c>).
    /// </summary>
    public static Guid Lowest(IEnumerable<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        return ids.MinBy(IdText, StringComparer.Ordinal);
    }

    /// <summary>A UUID's lowercase hyphenated text, the form PostgreSQL's <c>uuid::text</c> gives.</summary>
    public static string IdText(Guid id) => id.ToString("D");
}
