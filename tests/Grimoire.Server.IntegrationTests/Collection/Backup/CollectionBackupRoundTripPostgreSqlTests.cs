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
/// Export, then import, then export again (design Decisions 5 to 7 and 11, Account Marker): a
/// replace with the owner's own export after edits, deletions, and additions; a replace into an
/// owner on a fresh database with the same catalog; a replace into another owner on the same
/// database, whose copies take fresh ids; and a replace with that export's account removed into
/// another owner on a fresh database, which keeps the ids. Each second export equals the first
/// apart from <c>exported_at</c> (and, for another owner, the account and, for (c), the ids).
/// The collection holds every finish, condition, and game, and an unlinked MTG copy.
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
    /// their copies: the second export holds the same copies compared without ids, each id new
    /// and none of the first file's, under the other owner's account marker.
    /// </summary>
    [Fact]
    public async Task ReplacingIntoAnotherOwnerExportsTheCopiesUnderFreshIds()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, Seeded, Cancellation);
        var first = await ExportAsync(database, Owner, FirstExport);

        var preview = await PreviewAsync(database, first, ReplaceMode, OtherOwner);
        Assert.Equal(CollectionBackupAccountMatch.Other, preview.Backup.Account);
        await ApplyAsync(database, first, ReplaceMode, OtherOwner, preview.PreviewFingerprint);
        var second = await ExportAsync(database, OtherOwner, SecondExport);

        Assert.Equal(Seeded.OrderBy(static copy => copy.Id, IdOrder), await database.CopiesAsync(Owner, Cancellation));
        var firstDocument = CollectionBackupReader.Read(first);
        var secondDocument = CollectionBackupReader.Read(second);
        Assert.Equal(CollectionBackupAccount.Marker(OtherOwner), secondDocument.Header!.Account);
        var firstIds = firstDocument.Rows.Select(static row => row.CopyId!.Value).ToHashSet();
        Assert.All(secondDocument.Rows, row =>
        {
            Assert.DoesNotContain(row.CopyId!.Value, firstIds);
            Assert.Equal(4, row.CopyId!.Value.Version);
        });
        Assert.Equal(WithoutIds(firstDocument), WithoutIds(secondDocument));
    }

    /// <summary>
    /// (d) The first export with its account removed (a phone file that follows no account)
    /// replaces into another owner on a second fresh database: that owner's export is the file
    /// again, byte for byte, apart from <c>exported_at</c> and <c>account</c>.
    /// </summary>
    [Fact]
    public async Task ReplacingAFileWithNoAccountIntoAnotherOwnerKeepsItsIds()
    {
        byte[] first;
        await using (var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation))
        {
            await database.InsertAsync(Owner, Seeded, Cancellation);
            first = CollectionBackupStates.WithAccount(await ExportAsync(database, Owner, FirstExport), null);
        }

        await using var fresh = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var preview = await PreviewAsync(fresh, first, ReplaceMode, OtherOwner);
        Assert.Equal(CollectionBackupAccountMatch.None, preview.Backup.Account);
        await ApplyAsync(fresh, first, ReplaceMode, OtherOwner, preview.PreviewFingerprint);
        var second = await ExportAsync(fresh, OtherOwner, SecondExport);

        Assert.Equal(CollectionBackupAccount.Marker(OtherOwner), CollectionBackupReader.Read(second).Header!.Account);
        AssertSameApartFromExportedAt(first, CollectionBackupStates.WithAccount(second, null));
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
        var plan = Assert.IsType<GrimoireBackupImportPlan>(await pipeline.PreviewAsync(provider, file, mode, CollectionImportPlanInput.UseIds, owner, Cancellation));
        Assert.True(plan.Complete);
        Assert.Null(plan.Backup.FileIssue);
        return plan;
    }

    private static async Task ApplyAsync(CollectionBackupDatabase database, byte[] file, string mode, Guid owner, string previewFingerprint)
    {
        var (pipeline, provider) = database.Imports();
        var outcome = await pipeline.ApplyAsync(provider, file, mode, CollectionImportPlanInput.UseIds, previewFingerprint, owner, DiagnosticEvents.CollectionBrowserTransport, Cancellation);
        Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome);
    }

    // A read file's copies without their ids, in a stable order.
    private static List<CollectionBackupCopy> WithoutIds(CollectionBackupDocument document) =>
    [
        .. document.Rows
            .Select(static row => row.Copy! with { Id = Guid.Empty })
            .OrderBy(static copy => copy.ToString(), StringComparer.Ordinal)
    ];

    private static void AssertSameApartFromExportedAt(byte[] expected, byte[] actual)
    {
        Assert.NotEqual(ExportedAt().Match(Encoding.UTF8.GetString(expected)).Value, ExportedAt().Match(Encoding.UTF8.GetString(actual)).Value);
        Assert.Equal(
            ExportedAt().Replace(Encoding.UTF8.GetString(expected), string.Empty, 1),
            ExportedAt().Replace(Encoding.UTF8.GetString(actual), string.Empty, 1));
    }

    [GeneratedRegex("\"exported_at\":\"[^\"]*\"")]
    private static partial Regex ExportedAt();
}
