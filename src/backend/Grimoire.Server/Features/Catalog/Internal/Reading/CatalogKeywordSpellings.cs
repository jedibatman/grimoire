using System.Collections.Frozen;
using System.Collections.Immutable;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Reading;

/// <summary>
/// Keyword equality (add-mechanic-glossary design Decision 10): two keyword names are equal when,
/// after both are lowercased with .NET's <see cref="string.ToLowerInvariant"/>, they are ordinally
/// equal. PostgreSQL's <c>lower()</c>, which depends on the database's character-type setting,
/// never decides a match.
/// </summary>
internal static class CatalogKeywords
{
    /// <summary>The keyword-equality key of one name.</summary>
    public static string Key(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.ToLowerInvariant();
    }

    /// <summary>
    /// The keyword-equality keys of submitted keyword filters: each value trimmed, blanks dropped,
    /// lowercased, and duplicates removed keeping the first, in submitted order.
    /// </summary>
    public static string[] Normalize(IEnumerable<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<string>();
        foreach (var value in values)
        {
            ArgumentNullException.ThrowIfNull(value, nameof(values));
            var trimmed = UnicodeWhitespace.Trim(value);
            if (trimmed.Length == 0)
            {
                continue;
            }

            var key = Key(trimmed);
            if (seen.Add(key))
            {
                normalized.Add(key);
            }
        }

        return [.. normalized];
    }

    /// <summary>
    /// The catalog's stored keyword spellings grouped by keyword-equality key; each group in
    /// ordinal order.
    /// </summary>
    public static FrozenDictionary<string, ImmutableArray<string>> Index(IEnumerable<string> spellings)
    {
        ArgumentNullException.ThrowIfNull(spellings);

        return spellings
            .Distinct(StringComparer.Ordinal)
            .GroupBy(Key, StringComparer.Ordinal)
            .ToFrozenDictionary(
                static group => group.Key,
                static group => group.Order(StringComparer.Ordinal).ToImmutableArray(),
                StringComparer.Ordinal);
    }

    /// <summary>
    /// The exact stored spellings equal to any of <paramref name="keys"/> (keys from
    /// <see cref="Normalize"/>), in ordinal order without duplicates; empty when none matches.
    /// </summary>
    public static string[] Expand(FrozenDictionary<string, ImmutableArray<string>> index, IReadOnlyCollection<string> keys)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(keys);

        var spellings = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (index.TryGetValue(key, out var group))
            {
                spellings.UnionWith(group);
            }
        }

        return [.. spellings];
    }
}

/// <summary>
/// The catalog's distinct stored keyword spellings, kept per latest completed import identifier
/// (add-mechanic-glossary design Decision 10). Each use reads the latest completed import's
/// identifier, the same indexed read the rules support snapshot observes, and reads the spellings
/// again only when it changed. A race that stores an older import's spellings heals on the next
/// read, which sees the newer identifier.
/// </summary>
internal sealed class CatalogKeywordSpellings
{
    private Entry? _entry;

    /// <summary>The import the held spellings belong to, or null before the first read.</summary>
    internal Guid? HeldImportId => Volatile.Read(ref _entry)?.ImportId;

    /// <summary>
    /// The exact stored spellings equal to any of <paramref name="keys"/>, read on
    /// <paramref name="context"/>; empty when none matches.
    /// </summary>
    public async Task<string[]> ExpandAsync(
        CatalogDbContext context,
        IReadOnlyCollection<string> keys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(keys);

        var importId = await CatalogImportAuditReads.LatestSuccessful(context)
            .Select(static import => (Guid?)import.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var entry = Volatile.Read(ref _entry);
        if (entry is null || entry.ImportId != importId)
        {
            var spellings = await context.Database
                .SqlQueryRaw<string>(CatalogSearchSql.KeywordSpellingsSql)
                .ToListAsync(cancellationToken);
            entry = new Entry(importId, CatalogKeywords.Index(spellings));
            Volatile.Write(ref _entry, entry);
        }

        return CatalogKeywords.Expand(entry.Spellings, keys);
    }

    private sealed record Entry(Guid? ImportId, FrozenDictionary<string, ImmutableArray<string>> Spellings);
}
