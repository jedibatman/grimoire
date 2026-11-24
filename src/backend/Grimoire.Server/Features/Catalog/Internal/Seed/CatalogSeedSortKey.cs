using System.Globalization;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.Seed;

/// <summary>
/// One part of the seed sort key: a decoded JSON value, or the default that replaces
/// <c>null</c>, compared by type class and then value.
/// </summary>
internal readonly record struct SeedSortValue(SeedSortValueKind Kind, string Text)
{
    /// <summary>An absent key or JSON <c>null</c> becomes <paramref name="defaultValue"/>.</summary>
    public static SeedSortValue From(JsonElement? value, string defaultValue)
    {
        return value switch
        {
            null or { ValueKind: JsonValueKind.Null } => new(SeedSortValueKind.Binary, defaultValue),
            { ValueKind: JsonValueKind.String } text => new(SeedSortValueKind.Binary, text.GetString()!),
            { ValueKind: JsonValueKind.Number } number => new(SeedSortValueKind.Number, number.GetRawText()),
            { ValueKind: JsonValueKind.True } => new(SeedSortValueKind.Atom, "true"),
            { ValueKind: JsonValueKind.False } => new(SeedSortValueKind.Atom, "false"),
            { ValueKind: JsonValueKind.Object } other => new(SeedSortValueKind.Map, other.GetRawText()),
            { } other => new(SeedSortValueKind.List, other.GetRawText())
        };
    }

    /// <summary>
    /// Type classes order as number &lt; atom &lt; map &lt; list &lt; binary (a literal such as
    /// <c>true</c> is an atom, a string a binary). Binaries compare in
    /// byte order and numbers by value. Maps and lists, which Scryfall never sends for
    /// these fields, compare by their raw JSON text as an approximation.
    /// </summary>
    public static int Compare(SeedSortValue left, SeedSortValue right)
    {
        var compared = left.Kind.CompareTo(right.Kind);
        if (compared != 0)
        {
            return compared;
        }

        return left.Kind switch
        {
            SeedSortValueKind.Binary or SeedSortValueKind.Atom => CatalogText.CompareBinary(left.Text, right.Text),
            SeedSortValueKind.Number => double.Parse(left.Text, CultureInfo.InvariantCulture)
                .CompareTo(double.Parse(right.Text, CultureInfo.InvariantCulture)),
            _ => string.CompareOrdinal(left.Text, right.Text)
        };
    }
}

/// <summary>The type classes a sort value can take, in order.</summary>
internal enum SeedSortValueKind
{
    Number,
    Atom,
    Map,
    List,
    Binary
}

/// <summary>
/// The seed sort key: release date (default <c>9999-12-31</c>), set
/// type, set code, collector number, and name (each default <c>zzz</c>), then the print
/// <c>id</c>. The seed is written in descending order of this key.
/// </summary>
internal sealed record CatalogSeedSortKey(
    SeedSortValue ReleasedAt,
    SeedSortValue SetType,
    SeedSortValue Set,
    SeedSortValue CollectorNumber,
    SeedSortValue Name,
    SeedSortValue Id)
{
    public static CatalogSeedSortKey From(ProviderPayload payload)
    {
        return new CatalogSeedSortKey(
            SeedSortValue.From(payload.Get("released_at"), "9999-12-31"),
            SeedSortValue.From(payload.Get("set_type"), "zzz"),
            SeedSortValue.From(payload.Get("set"), "zzz"),
            SeedSortValue.From(payload.Get("collector_number"), "zzz"),
            SeedSortValue.From(payload.Get("name"), "zzz"),
            SeedSortValue.From(payload.Get("id"), string.Empty));
    }

    /// <summary>Ascending tuple order; the seed sorts by its reverse.</summary>
    public static int Compare(CatalogSeedSortKey left, CatalogSeedSortKey right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var compared = SeedSortValue.Compare(left.ReleasedAt, right.ReleasedAt);
        if (compared == 0)
        {
            compared = SeedSortValue.Compare(left.SetType, right.SetType);
        }

        if (compared == 0)
        {
            compared = SeedSortValue.Compare(left.Set, right.Set);
        }

        if (compared == 0)
        {
            compared = SeedSortValue.Compare(left.CollectorNumber, right.CollectorNumber);
        }

        if (compared == 0)
        {
            compared = SeedSortValue.Compare(left.Name, right.Name);
        }

        return compared != 0 ? compared : SeedSortValue.Compare(left.Id, right.Id);
    }
}
