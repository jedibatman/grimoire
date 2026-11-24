using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Banlists;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Decks.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Decks.Persistence.DecksPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Decks.Banlists;

/// <summary>
/// The published banlist reader on the rows of <c>tests/Fixtures/decks/banlists.sql</c>, as
/// the web role behind a verified marker: the latest completed snapshot for a format, its
/// listed fields, its entries in normalized-name then source-name order, the undated
/// selection rules, no snapshot at all, and the web role's refusal to write either table.
/// </summary>
[Collection(DecksPersistencePostgreSqlTestGroup.Name)]
public sealed class DeckCommanderBanlistReaderTests(PostgreSqlFixture fixture)
{
    private static readonly Guid Latest = Guid.Parse("b1000000-0000-4000-8000-000000000001");
    private static readonly Guid EmrakulTheAeonsTorn = Guid.Parse("900ca697-ad38-4b2b-bc74-2ff7eb6ea951");
    private static readonly Guid BlackLotus = Guid.Parse("5089ec1a-f881-4d55-af14-5d996171203b");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// The latest effective date wins over an older date ingested later and over a later
    /// undated snapshot, and failed and started snapshots are never chosen.
    /// </summary>
    [Fact]
    public async Task TheLatestCompletedDatedSnapshotIsSelectedWithItsFields()
    {
        await using var world = await ReaderWorld.CreateAsync(fixture);

        var snapshot = await world.ReadAsync("commander");

        Assert.NotNull(snapshot);
        Assert.Equal(
            (Latest, "commander", "url", "https://example.test/commander-banlist", "2026-04-17",
                "1111111111111111111111111111111111111111111111111111111111111111", new DateOnly(2026, 4, 17), "completed",
                new DateTimeOffset(2026, 4, 18, 10, 0, 0, TimeSpan.Zero), 6, 3),
            (snapshot.Id, snapshot.Format, snapshot.SourceKind, snapshot.SourceUri, snapshot.SourceVersion, snapshot.SourceSha256,
                snapshot.EffectiveDate, snapshot.Status, snapshot.IngestedAt, snapshot.EntryCount, snapshot.UnresolvedEntryCount));
        Assert.Equal(TimeSpan.Zero, snapshot.IngestedAt.Offset);
    }

    /// <summary>
    /// The entries come in normalized-name order and keep each resolution outcome: resolved
    /// entries name their Oracle card, unresolved and ambiguous ones none, the companion
    /// restriction keeps its condition, and the category entry its category.
    /// </summary>
    [Fact]
    public async Task TheEntriesKeepEveryResolutionOutcomeInNormalizedNameOrder()
    {
        await using var world = await ReaderWorld.CreateAsync(fixture);

        var snapshot = await world.ReadAsync("commander");

        Assert.Equal(
            [
                new DeckCommanderBanlistEntry(null, "Alpha Card", "alpha card", "banned", null, null, "ambiguous", "Multiple local Oracle cards matched."),
                new DeckCommanderBanlistEntry(BlackLotus, "  Black   Lotus ", "black lotus", "banned", null, null, "resolved", null),
                new DeckCommanderBanlistEntry(null, "Conspiracy cards", "conspiracy cards", "category", null, "conspiracy", "category", "Category entry does not resolve to one card."),
                new DeckCommanderBanlistEntry(EmrakulTheAeonsTorn, "Emrakul, the Aeons Torn", "emrakul, the aeons torn", "banned", null, null, "resolved", null),
                new DeckCommanderBanlistEntry(null, "Lutri, the Spellchaser", "lutri, the spellchaser", "companion_only", "Banned as companion.", null, "unresolved", "No local Oracle card matched."),
                new DeckCommanderBanlistEntry(null, "Missing Relic", "missing relic", "banned", null, null, "unresolved", "No local Oracle card matched.")
            ],
            snapshot!.Entries);
    }

    /// <summary>
    /// Entries that share a normalized name follow their source names, in the database's own
    /// text order.
    /// </summary>
    [Fact]
    public async Task EntriesSharingANormalizedNameFollowTheirSourceNames()
    {
        await using var world = await ReaderWorld.CreateAsync(fixture);
        var snapshot = Guid.Parse("b1000000-0000-4000-8000-0000000000a1");
        await world.InsertSnapshotAsync(snapshot, "duel", effectiveDate: "2026-05-01", ingestedAt: "2026-05-01 00:00:00");
        string[] inserted = ["Sol  Ring", "sol ring", "SOL RING", "Sol Ring"];
        foreach (var name in inserted)
        {
            await world.InsertEntryAsync(snapshot, "duel", name, "sol ring");
        }

        var expected = await fixture.ScalarAdminAsync<string[]>(
            $"SELECT array_agg(source_name ORDER BY normalized_name, source_name) FROM public.mtg_banlist_entries WHERE banlist_snapshot_id = '{snapshot}'",
            Cancellation);
        Assert.NotEqual(inserted, expected);

        var read = await world.ReadAsync("duel");

        Assert.Equal(expected, read!.Entries.Select(static entry => entry.SourceName));
    }

    /// <summary>Completed undated snapshots ingested in different seconds: the later ingestion wins.</summary>
    [Fact]
    public async Task UndatedSnapshotsWithDistinctSecondsPreferTheLaterIngestion()
    {
        await using var world = await ReaderWorld.CreateAsync(fixture);
        var earlier = Guid.Parse("b1000000-0000-4000-8000-0000000000b1");
        var later = Guid.Parse("b1000000-0000-4000-8000-0000000000b2");
        await world.InsertSnapshotAsync(later, "oathbreaker", effectiveDate: null, ingestedAt: "2026-05-01 12:00:01");
        await world.InsertSnapshotAsync(earlier, "oathbreaker", effectiveDate: null, ingestedAt: "2026-05-01 12:00:00");

        var read = await world.ReadAsync("oathbreaker");

        Assert.Equal(later, read!.Id);
    }

    /// <summary>
    /// Completed undated snapshots ingested within one second tie: the reader answers one of
    /// them, without a guaranteed choice.
    /// </summary>
    [Fact]
    public async Task UndatedSnapshotsSharingASecondAnswerOneOfThem()
    {
        await using var world = await ReaderWorld.CreateAsync(fixture);
        Guid[] tied = [Guid.Parse("b1000000-0000-4000-8000-0000000000c1"), Guid.Parse("b1000000-0000-4000-8000-0000000000c2")];
        foreach (var id in tied)
        {
            await world.InsertSnapshotAsync(id, "oathbreaker", effectiveDate: null, ingestedAt: "2026-05-01 12:00:00");
        }

        await world.InsertSnapshotAsync(
            Guid.Parse("b1000000-0000-4000-8000-0000000000c3"),
            "oathbreaker",
            effectiveDate: null,
            ingestedAt: "2026-05-01 11:59:59");

        var read = await world.ReadAsync("oathbreaker");

        Assert.Contains(read!.Id, tied);
    }

    /// <summary>
    /// The reader's own tie-break (design Decision 7): among undated snapshots sharing an
    /// ingestion second, the highest identifier wins, whatever order they were written in.
    /// </summary>
    [Fact]
    public async Task UndatedSnapshotsSharingASecondPreferTheHighestIdentifier()
    {
        await using var world = await ReaderWorld.CreateAsync(fixture);
        var lower = Guid.Parse("b1000000-0000-4000-8000-0000000000d1");
        var higher = Guid.Parse("b1000000-0000-4000-8000-0000000000d2");
        await world.InsertSnapshotAsync(lower, "oathbreaker", effectiveDate: null, ingestedAt: "2026-05-01 12:00:00");
        await world.InsertSnapshotAsync(higher, "oathbreaker", effectiveDate: null, ingestedAt: "2026-05-01 12:00:00");

        var read = await world.ReadAsync("oathbreaker");

        Assert.Equal(higher, read!.Id);
    }

    /// <summary>
    /// With no completed snapshot for the format the reader answers an available null, the
    /// input that makes Commander validation record the banlist-snapshot warning, and writes
    /// nothing.
    /// </summary>
    [Theory]
    [InlineData("brawl")]
    [InlineData("commander")]
    public async Task NoCompletedSnapshotReadsAsNullAndWritesNothing(string format)
    {
        await using var world = await ReaderWorld.CreateAsync(fixture);
        if (format == "commander")
        {
            await fixture.ExecuteMigratorAsync(
                "DELETE FROM public.mtg_banlist_snapshots WHERE status = 'completed';",
                Cancellation);
        }

        var before = await DeckRowDigestAsync(fixture, Cancellation);

        var result = await world.Reader.ReadLatestAsync(format, Cancellation);

        Assert.Equal(new DecksResult<DeckCommanderBanlistSnapshot?>.Available(null), result);
        Assert.Equal(before, await DeckRowDigestAsync(fixture, Cancellation));
        Assert.All(world.Contexts.Statements, static statement =>
            Assert.Matches("^\\s*(SELECT|START TRANSACTION|BEGIN|COMMIT)", statement.ToUpperInvariant()));
    }

    /// <summary>The production registration resolves the reader as the published contract.</summary>
    [Fact]
    public async Task ThePublishedReaderResolvesFromTheFeature()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await LoadBanlistsAsync(fixture, Cancellation);
        await using var guarded = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), Cancellation);

        var reader = guarded.GetRequiredService<IDeckCommanderBanlistReader>();
        var result = await reader.ReadLatestAsync("commander", Cancellation);

        Assert.IsType<DeckCommanderBanlistReader>(reader);
        Assert.Equal(Latest, Assert.IsType<DecksResult<DeckCommanderBanlistSnapshot?>.Available>(result).Value!.Id);
    }

    public static TheoryData<string> WebRoleWrites() => new()
    {
        """
        INSERT INTO public.mtg_banlist_snapshots (id, format, source_kind, source_uri, source_version, source_sha256,
            status, ingested_at, inserted_at, updated_at)
        VALUES ('b9000000-0000-4000-8000-000000000001', 'commander', 'manual', 'manual', 'v', 'sha', 'completed',
            now(), now(), now())
        """,
        """
        INSERT INTO public.mtg_banlist_entries (id, banlist_snapshot_id, format, source_name, normalized_name,
            restriction_kind, resolution_status, inserted_at, updated_at)
        VALUES ('b9000000-0000-4000-8000-000000000002', 'b1000000-0000-4000-8000-000000000001', 'commander', 'Sol Ring',
            'sol ring', 'banned', 'unresolved', now(), now())
        """,
        "UPDATE public.mtg_banlist_snapshots SET status = 'failed' WHERE id = 'b1000000-0000-4000-8000-000000000001'",
        "UPDATE public.mtg_banlist_entries SET oracle_card_id = NULL",
        "DELETE FROM public.mtg_banlist_entries",
        "DELETE FROM public.mtg_banlist_snapshots WHERE status = 'failed'",
        "TRUNCATE public.mtg_banlist_entries"
    };

    /// <summary>
    /// Before a rules shape step is registered, PostgreSQL refuses every banlist write by the
    /// web role for lack of privilege, and no banlist row changes.
    /// </summary>
    [Theory]
    [MemberData(nameof(WebRoleWrites))]
    public async Task TheWebRoleCannotWriteTheBanlistTables(string sql)
    {
        await using var world = await ReaderWorld.CreateAsync(fixture);
        var before = await DeckRowDigestAsync(fixture, Cancellation);
        await using var connection = new NpgsqlConnection(fixture.WebConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);

        var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Cancellation));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        Assert.Equal(before, await DeckRowDigestAsync(fixture, Cancellation));
    }

    /// <summary>A migrated database with the catalog and banlist fixtures and a reader over the web role.</summary>
    private sealed class ReaderWorld : IAsyncDisposable
    {
        private readonly PostgreSqlFixture _fixture;
        private readonly ServiceProvider _services;

        private ReaderWorld(PostgreSqlFixture fixture, ServiceProvider services)
        {
            _fixture = fixture;
            _services = services;
            Contexts = new RecordingDecksContextFactory(fixture.WebConnectionString);
            Reader = new DeckCommanderBanlistReader(services.GetRequiredService<IDecksAvailabilityGate>(), Contexts);
        }

        public RecordingDecksContextFactory Contexts { get; }

        public DeckCommanderBanlistReader Reader { get; }

        public static async Task<ReaderWorld> CreateAsync(PostgreSqlFixture fixture)
        {
            await fixture.ResetAsync(Cancellation);
            await fixture.MigrateAsync(Cancellation);
            await LoadBanlistsAsync(fixture, Cancellation);
            var services = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), Cancellation);
            return new ReaderWorld(fixture, services);
        }

        public async Task<DeckCommanderBanlistSnapshot?> ReadAsync(string format)
        {
            var result = await Reader.ReadLatestAsync(format, Cancellation);
            return Assert.IsType<DecksResult<DeckCommanderBanlistSnapshot?>.Available>(result).Value;
        }

        public Task InsertSnapshotAsync(Guid id, string format, string? effectiveDate, string ingestedAt) =>
            _fixture.ExecuteMigratorAsync(
                $"""
                INSERT INTO public.mtg_banlist_snapshots (id, format, source_kind, source_uri, source_version, source_sha256,
                    effective_date, status, entry_count, unresolved_entry_count, ingested_at, inserted_at, updated_at)
                VALUES ('{id}', '{format}', 'manual', 'manual', '{id:N}', '{id:N}',
                    {(effectiveDate is null ? "NULL" : $"'{effectiveDate}'")}, 'completed', 0, 0,
                    '{ingestedAt}', '{ingestedAt}', '{ingestedAt}');
                """,
                Cancellation);

        public Task InsertEntryAsync(Guid snapshot, string format, string sourceName, string normalizedName) =>
            _fixture.ExecuteMigratorAsync(
                $"""
                INSERT INTO public.mtg_banlist_entries (id, banlist_snapshot_id, format, source_name, normalized_name,
                    restriction_kind, resolution_status, inserted_at, updated_at)
                VALUES ('{Guid.NewGuid()}', '{snapshot}', '{format}', '{sourceName}', '{normalizedName}',
                    'banned', 'unresolved', now(), now());
                """,
                Cancellation);

        public ValueTask DisposeAsync() => _services.DisposeAsync();
    }
}
