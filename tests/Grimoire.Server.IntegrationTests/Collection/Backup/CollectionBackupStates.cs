using System.Globalization;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// The shared fixtures as plain records, mapped member by member with no backup rule: the
/// copies of a <c>states/</c> file and the prints of <c>catalog.json</c>. The tests seed and
/// compare with these, so a reader defect cannot hide in both sides of a comparison.
/// </summary>
internal static class CollectionBackupStates
{
    /// <summary>The copies of a state file, in file order.</summary>
    public static IReadOnlyList<CollectionBackupCopy> Copies(string relative) =>
        [.. CollectionBackupContractFixtures.Json(relative).GetProperty("copies").EnumerateArray().Select(Copy)];

    /// <summary><c>catalog.json</c>'s prints by id, as the catalog lookup answers them.</summary>
    public static IReadOnlyDictionary<Guid, CatalogPrintReference> Prints() =>
        CollectionBackupContractFixtures.CatalogPrints.ToDictionary(
            static print => print.Id,
            static print => new CatalogPrintReference(
                print.Id,
                print.Name,
                print.SetCode,
                print.CollectorNumber,
                print.Finishes.Contains("nonfoil"),
                print.Finishes.Contains("foil"),
                print.Finishes.Contains("etched"),
                print.OracleCardId));

    /// <summary>
    /// A web file's bytes with its header's <c>"account":</c> value replaced by
    /// <paramref name="account"/> (quoted lowercase text, or <c>null</c>), every other byte
    /// unchanged: a golden file as a seeded owner, whose id each run makes anew, exports it.
    /// </summary>
    public static byte[] WithAccount(byte[] file, Guid? account)
    {
        var text = Encoding.UTF8.GetString(file);
        const string Member = "\"account\":";
        var start = text.IndexOf(Member, StringComparison.Ordinal);
        var end = text.IndexOf(",\"copies\":[", StringComparison.Ordinal);
        Assert.True(start > 0 && end > start, "the file's header has no account before copies");
        var value = account is { } marker ? $"\"{CollectionBackupFormat.IdText(marker)}\"" : "null";
        return Encoding.UTF8.GetBytes(string.Concat(text.AsSpan(0, start + Member.Length), value, text.AsSpan(end)));
    }

    /// <summary>
    /// Asserts the owner's copies after an apply against the case's <c>after</c> (design,
    /// <c>expect.freshIds</c>): without fresh ids, copy for copy, every member; with them, a
    /// copy whose id is in <c>after</c> equals that copy, and the others, without their ids,
    /// equal the rest of <c>after</c> as multisets, each id a version 4 UUID that is neither a
    /// row id of the file nor an id in <c>before</c>.
    /// </summary>
    public static void AssertAfter(
        CollectionBackupExpectation expect,
        IReadOnlyList<CollectionBackupCopy> before,
        IEnumerable<Guid> fileIds,
        IReadOnlyList<CollectionBackupCopy> actual)
    {
        var expected = Copies(expect.After!);
        if (!expect.FreshIds)
        {
            Assert.Equal(
                expected.OrderBy(static copy => copy.Id, CollectionBackupFormat.IdOrder),
                actual.OrderBy(static copy => copy.Id, CollectionBackupFormat.IdOrder));
            return;
        }

        var byId = expected.ToDictionary(static copy => copy.Id);
        var kept = actual.Where(copy => byId.ContainsKey(copy.Id)).ToList();
        foreach (var copy in kept)
        {
            Assert.Equal(byId[copy.Id], copy);
        }

        var fresh = actual.Where(copy => !byId.ContainsKey(copy.Id)).ToList();
        var taken = fileIds.Concat(before.Select(static copy => copy.Id)).ToHashSet();
        Assert.All(fresh, copy =>
        {
            Assert.Equal(4, copy.Id.Version);
            Assert.DoesNotContain(copy.Id, taken);
        });
        var keptIds = kept.Select(static copy => copy.Id).ToHashSet();
        Assert.Equal(
            Anonymous(expected.Where(copy => !keptIds.Contains(copy.Id))),
            Anonymous(fresh));
    }

    // Copies without their ids, in a stable order, for a multiset comparison.
    private static List<CollectionBackupCopy> Anonymous(IEnumerable<CollectionBackupCopy> copies) =>
        [.. copies.Select(static copy => copy with { Id = Guid.Empty }).OrderBy(static copy => copy.ToString(), StringComparer.Ordinal)];

    public static DateTime Instant(string text) =>
        DateTime.ParseExact(text, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private static CollectionBackupCopy Copy(JsonElement copy) => new(
        Guid.Parse(copy.GetProperty("id").GetString()!),
        copy.GetProperty("game").GetString()!,
        copy.GetProperty("name").GetString()!,
        copy.GetProperty("set_code").GetString(),
        copy.GetProperty("collector_number").GetString(),
        copy.GetProperty("catalog_print_id").GetString() is { } print ? Guid.Parse(print) : null,
        copy.GetProperty("finish").GetString()!,
        copy.GetProperty("condition").GetString()!,
        copy.GetProperty("notes").GetString(),
        Instant(copy.GetProperty("inserted_at").GetString()!),
        Instant(copy.GetProperty("updated_at").GetString()!));
}
