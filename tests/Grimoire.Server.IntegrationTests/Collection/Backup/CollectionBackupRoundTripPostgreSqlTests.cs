using System.Text;
using System.Text.RegularExpressions;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.Time.Testing;
using static Grimoire.Server.Features.Collection.Internal.Backup.CollectionBackupFormat;
using static Grimoire.Server.IntegrationTests.Collection.Backup.CollectionBackupTestFiles;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// Export, then import, then export again (design Decisions 5 to 7 and 11): a replace with the
/// owner's own export after edits, deletions, and additions; a replace into an owner on a fresh
/// database with the same catalog; and a replace into another owner on the same database,
/// whose copies take the derived ids. Each second export equals the first apart from
/// <c>exported_at</c> (and, for another owner, the ids). The collection holds every finish,
/// condition, and game, and an unlinked MTG copy.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed partial class CollectionBackupRoundTripPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid Bolt = Guid.Parse("b14fae63-2e82-49c1-8e62-d84a65f27479");

    private static readonly Guid Counterspell = Guid.Parse("3a8c2e5d-9f41-4b7a-a2c6-5e0d1f7b8c93");

    private static readonly Guid Delver = Guid.Parse("9d3e7a21-4b6c-4f08-8e15-c2a9b7d0e463");

    private static readonly DateTime Time = CollectionBackupStates.Instant(Timestamp);

    private static readonly DateTimeOffset FirstExport = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset SecondExport = new(2026, 12, 9, 8, 30, 0, TimeSpan.Zero);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static Guid Owner => CollectionBackupDatabase.Owner;

    private static Guid OtherOwner => CollectionBackupDatabase.OtherOwner;

    /// <summary>Every finish, condition, and game, an unlinked MTG copy, and notes that need escaping.</summary>
    private static IReadOnlyList<CollectionBackupCopy> Seeded { get; } =
    [
        new(Guid.Parse(Id(7)), "mtg", "Lightning Bolt", "STA", "105", Bolt, "nonfoil", "mint", "trade binder", Time, Time),
        new(Guid.Parse(Id(3)), "mtg", "Lightning Bolt", "STA", "105", Bolt, "foil", "near_mint", null, Time, Time.AddHours(1)),
        new(Guid.Parse(Id(9)), "mtg", "Lightning Bolt", "STA", "105", Bolt, "etched", "light_played", "a \"quoted\"\nline \\ \U0001F0A1", Time, Time.AddDays(2)),
        new(Guid.Parse(Id(1)), "mtg", "Counterspell", "MH2", "267", Counterspell, "nonfoil", "moderately_played", null, Time, Time),
        new(Guid.Parse(Id(5)), "mtg", "Delver of Secrets // Insectile Aberration", "ISD", "51", Delver, "foil", "heavily_played", null, Time, Time),
        new(Guid.Parse(Id(2)), "mtg", "Unlinked Card", "OLD", "12", null, "unknown", "damaged", null, Time, Time),
        new(Guid.Parse(Id(8)), "pokemon", "Pikachu", "BS", "58", null, "nonfoil", "near_mint", null, Time, Time),
        new(Guid.Parse(Id(4)), "lorcana", "Elsa", "TFC", "42", null, "foil", "near_mint", null, Time, Time),
        new(Guid.Parse(Id(6)), "yugioh", "Dark Magician", "LOB", "5", null, "nonfoil", "near_mint", null, Time, Time),
        new(Guid.Parse(Id(10)), "other", "Test Card", null, null, null, "nonfoil", "near_mint", null, Time, Time)
    ];

    /// <summary>(a) The owner edits, deletes, and adds copies, then replaces with their export: the next export is the first again.</summary>
    [Fact]
    public async Task ReplacingWithTheOwnersOwnExportAfterChangesExportsTheSameFile()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, Seeded, Cancellation);
        var first = await ExportAsync(database, Owner, FirstExport);

        await database.Catalog.ExecuteAsync(
            $"UPDATE public.cards SET notes = 'edited', updated_at = updated_at + interval '5 days' WHERE id = '{Id(3)}'",
            Cancellation);
        await database.Catalog.ExecuteAsync($"DELETE FROM public.cards WHERE id = '{Id(1)}'", Cancellation);
        await database.InsertAsync(
            Owner,
            [new(Guid.Parse(Id(11)), "mtg", "Counterspell", "MH2", "267", Counterspell, "nonfoil", "near_mint", null, Time, Time)],
            Cancellation);

        var preview = await PreviewAsync(database, first, ReplaceMode, Owner);
        Assert.Equal((1, 1, 1), (preview.Backup.Totals.CopiesToCreate, preview.Backup.Totals.CopiesToUpdate, preview.Backup.Totals.CopiesToDelete));
        await ApplyAsync(database, first, ReplaceMode, Owner, preview.PreviewFingerprint);

        AssertSameApartFromExportedAt(first, await ExportAsync(database, Owner, SecondExport));
    }

    /// <summary>(b) The export replaces an owner's collection on a second fresh database with the same catalog.</summary>
    [Fact]
    public async Task ReplacingIntoAFreshDatabaseExportsTheSameFile()
    {
        byte[] first;
        await using (var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation))
        {
            await database.InsertAsync(Owner, Seeded, Cancellation);
            first = await ExportAsync(database, Owner, FirstExport);
        }

        await using var fresh = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        Assert.Empty(await fresh.CopiesAsync(Owner, Cancellation));
        var preview = await PreviewAsync(fresh, first, ReplaceMode, Owner);
        await ApplyAsync(fresh, first, ReplaceMode, Owner, preview.PreviewFingerprint);

        AssertSameApartFromExportedAt(first, await ExportAsync(fresh, Owner, SecondExport));
    }

    /// <summary>
    /// (c) Another owner on the same database replaces with the first owner's export, who keeps
    /// their copies: the second export is the first with each id replaced by its derived id for
    /// the other owner, sorted again by the new ids.
    /// </summary>
    [Fact]
    public async Task ReplacingIntoAnotherOwnerExportsTheFileUnderDerivedIds()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, Seeded, Cancellation);
        var first = await ExportAsync(database, Owner, FirstExport);
        Assert.Equal(first, Rewrite(first, static id => id));

        var preview = await PreviewAsync(database, first, ReplaceMode, OtherOwner);
        await ApplyAsync(database, first, ReplaceMode, OtherOwner, preview.PreviewFingerprint);

        Assert.Equal(
            Seeded.OrderBy(static copy => copy.Id, IdOrder),
            await database.CopiesAsync(Owner, Cancellation));
        AssertSameApartFromExportedAt(
            Rewrite(first, static id => CollectionBackupIds.Derive(OtherOwner, id)),
            await ExportAsync(database, OtherOwner, SecondExport));
    }

    private static async Task<byte[]> ExportAsync(CollectionBackupDatabase database, Guid owner, DateTimeOffset now)
    {
        var response = new CollectionBackupExportPostgreSqlTests.RecordingResponse();
        await new CollectionExportPipeline(database.Contexts, new CollectionExportActivity(), new FakeTimeProvider(now), database.Logger<CollectionExportPipeline>())
            .ExportAsync(new GrimoireBackupExportProvider(), owner, DiagnosticEvents.CollectionBrowserTransport, response, Cancellation);
        Assert.False(response.Aborted);
        return response.Bytes;
    }

    private static async Task<GrimoireBackupImportPlan> PreviewAsync(CollectionBackupDatabase database, byte[] file, string mode, Guid owner)
    {
        var (pipeline, provider) = database.Imports();
        var plan = Assert.IsType<GrimoireBackupImportPlan>(await pipeline.PreviewAsync(provider, file, mode, owner, Cancellation));
        Assert.True(plan.Complete);
        Assert.Null(plan.Backup.FileIssue);
        return plan;
    }

    private static async Task ApplyAsync(CollectionBackupDatabase database, byte[] file, string mode, Guid owner, string previewFingerprint)
    {
        var (pipeline, provider) = database.Imports();
        var outcome = await pipeline.ApplyAsync(provider, file, mode, previewFingerprint, owner, DiagnosticEvents.CollectionBrowserTransport, Cancellation);
        Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome);
    }

    /// <summary>The export with each copy's id mapped and the copies sorted again by the new ids.</summary>
    private static byte[] Rewrite(byte[] export, Func<Guid, Guid> map)
    {
        var lines = Encoding.UTF8.GetString(export).Split('\n');
        Assert.Equal(["]}", ""], lines[^2..]);
        var copies = lines[1..^2]
            .Select(static line => line.TrimEnd(','))
            .Select(line =>
            {
                var id = map(Guid.Parse(CopyId().Match(line).Groups[1].Value));
                return (Id: id, Line: CopyId().Replace(line, $"{{\"id\":\"{IdText(id)}\"", 1));
            })
            .OrderBy(static copy => copy.Id, IdOrder)
            .Select(static copy => copy.Line);
        return Encoding.UTF8.GetBytes(lines[0] + "\n" + string.Join(",\n", copies) + "\n]}\n");
    }

    private static void AssertSameApartFromExportedAt(byte[] expected, byte[] actual)
    {
        Assert.NotEqual(ExportedAt().Match(Encoding.UTF8.GetString(expected)).Value, ExportedAt().Match(Encoding.UTF8.GetString(actual)).Value);
        Assert.Equal(
            ExportedAt().Replace(Encoding.UTF8.GetString(expected), string.Empty, 1),
            ExportedAt().Replace(Encoding.UTF8.GetString(actual), string.Empty, 1));
    }

    [GeneratedRegex("^\\{\"id\":\"([0-9a-f-]{36})\"")]
    private static partial Regex CopyId();

    [GeneratedRegex("\"exported_at\":\"[^\"]*\"")]
    private static partial Regex ExportedAt();
}
