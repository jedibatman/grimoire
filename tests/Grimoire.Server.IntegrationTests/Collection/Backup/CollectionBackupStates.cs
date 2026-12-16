using System.Globalization;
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
