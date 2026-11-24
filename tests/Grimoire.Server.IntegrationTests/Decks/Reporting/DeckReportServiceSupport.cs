using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Reporting;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Decks.Reporting;

/// <summary>
/// The deck report tests' own PostgreSQL collection: one container holding the catalog read
/// fixture plus the deck supplement. Each test removes the users, decks, copies, and catalog
/// rows it adds, and restores any import source time it sets.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DeckReportPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "deck-report-postgresql";
}

/// <summary>A deck entry to seed; a null <see cref="Id"/> gets a fresh one.</summary>
internal sealed record SeededEntry(
    DeckSection Section,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    int Quantity,
    DateTime InsertedAt,
    Guid? Id = null);

/// <summary>A deck commander to seed.</summary>
internal sealed record SeededCommander(Guid OracleCardId, Guid? CatalogPrintId);

/// <summary>
/// The report service over the production <see cref="ICatalogDeckCards"/> (lane K's host,
/// read as the web role with a fixed clock) and the production
/// <see cref="ICollectionOwnedCopyCounts"/>, each behind a recorder. Deck, user, copy, and
/// catalog rows are seeded as the migration role and removed on dispose; the request is read
/// back from the seeded deck rows as a workspace read would load them.
/// </summary>
internal sealed class DeckReportTestHost : IAsyncDisposable
{
    /// <summary>Command Tower's CMD print, the template for the prints of added catalog cards.</summary>
    private static readonly Guid TemplatePrint = Guid.Parse("46982091-cc78-4171-8b3d-d07592684728");

    private static readonly DateTime Filler = new(2026, 1, 15, 0, 0, 0, DateTimeKind.Unspecified);

    private readonly DeckCatalogTestHost _catalog;
    private readonly ServiceProvider _services;
    private readonly List<Guid> _users = [];
    private readonly List<Guid> _oracleCards = [];
    private readonly List<Guid> _prints = [];

    private DeckReportTestHost(DeckCatalogTestHost catalog, ServiceProvider services, bool collectionUnavailable)
    {
        _catalog = catalog;
        _services = services;
        ICollectionOwnedCopyCounts counts = collectionUnavailable
            ? new CollectionOwnedCopyCounts(
                new AbsentCollectionProbe(),
                services.GetRequiredService<IDbContextFactory<CollectionDbContext>>(),
                services.GetRequiredService<ICatalogPrintLookup>())
            : services.GetRequiredService<ICollectionOwnedCopyCounts>();
        CatalogCards = new RecordingCatalogDeckCards(catalog.Cards, Reads);
        OwnedCopyCounts = new RecordingOwnedCopyCounts(counts, Reads);
        Service = new DeckReportService(CatalogCards, OwnedCopyCounts);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public PostgreSqlFixture Fixture => _catalog.Fixture;

    /// <summary>The reads the service made, in order: <c>catalog</c> and <c>collection</c>.</summary>
    public List<string> Reads { get; } = [];

    public RecordingCatalogDeckCards CatalogCards { get; }

    public RecordingOwnedCopyCounts OwnedCopyCounts { get; }

    public DeckReportService Service { get; }

    /// <summary>
    /// A host over the fixture's database, prepared once per container by lane K's host.
    /// <paramref name="catalogReadiness"/> replaces the catalog readiness; with
    /// <paramref name="collectionUnavailable"/>, the production owned-copy counts see an
    /// absent collection.
    /// </summary>
    public static async Task<DeckReportTestHost> CreateAsync(
        PostgreSqlFixture fixture,
        ICatalogReadiness? catalogReadiness = null,
        bool collectionUnavailable = false)
    {
        var catalog = await DeckCatalogTestHost.CreateAsync(fixture, catalogReadiness);
        try
        {
            var services = await ServerServices.CreateGuardedAsync(
                fixture.ServerSettings(),
                Cancellation,
                timeProvider: new ManualTimeProvider(DeckCatalogTestHost.FixedNow));
            return new DeckReportTestHost(catalog, services, collectionUnavailable);
        }
        catch
        {
            await catalog.DisposeAsync();
            throw;
        }
    }

    public Task<DeckReportResult> BuildAsync(DeckReportRequest request) => Service.BuildAsync(request, Cancellation);

    /// <summary>Builds the report and requires it to have been built.</summary>
    public async Task<DeckReportResult.Built> BuiltAsync(DeckReportRequest request) =>
        Assert.IsType<DeckReportResult.Built>(await BuildAsync(request));

    /// <summary>Sets the decisive import's source time as the migration role; tests restore it to null.</summary>
    public Task SetCatalogDataTimeAsync(DateTime? sourceUpdatedAt) => _catalog.SetCatalogDataTimeAsync(sourceUpdatedAt);

    public async Task<Guid> AddUserAsync()
    {
        var id = Guid.NewGuid();
        _users.Add(id);
        await ExecuteAsync(
            """
            INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
            VALUES (@id, @email, now(), now(), now())
            """,
            Uuid("id", id),
            new NpgsqlParameter("email", NpgsqlDbType.Text) { Value = $"deck-report-{id:N}@example.test" });
        return id;
    }

    /// <summary>Seeds a deck with its entries and commanders, in commander position order.</summary>
    public async Task<Guid> AddDeckAsync(
        Guid owner,
        string format,
        IReadOnlyList<SeededEntry> entries,
        IReadOnlyList<SeededCommander>? commanders = null)
    {
        var deck = Guid.NewGuid();
        await ExecuteAsync(
            """
            INSERT INTO public.decks (id, name, format, notes, user_id, inserted_at, updated_at)
            VALUES (@id, 'Report Deck', @format, NULL, @owner, @at, @at)
            """,
            Uuid("id", deck),
            new NpgsqlParameter("format", NpgsqlDbType.Varchar) { Value = format },
            Uuid("owner", owner),
            Timestamp("at", Filler));

        foreach (var entry in entries)
        {
            await ExecuteAsync(
                """
                INSERT INTO public.deck_entries (id, section, quantity, deck_id, oracle_card_id, catalog_print_id, inserted_at, updated_at)
                VALUES (@id, @section, @quantity, @deck, @oracle, @print, @at, @at)
                """,
                Uuid("id", entry.Id ?? Guid.NewGuid()),
                new NpgsqlParameter("section", NpgsqlDbType.Varchar) { Value = SectionToken(entry.Section) },
                new NpgsqlParameter("quantity", NpgsqlDbType.Integer) { Value = entry.Quantity },
                Uuid("deck", deck),
                Uuid("oracle", entry.OracleCardId),
                Uuid("print", entry.CatalogPrintId),
                Timestamp("at", entry.InsertedAt));
        }

        for (var position = 0; position < (commanders?.Count ?? 0); position++)
        {
            var commander = commanders![position];
            await ExecuteAsync(
                """
                INSERT INTO public.deck_commanders
                    (id, commander_designation_id, role, position, deck_id, oracle_card_id, catalog_print_id, inserted_at, updated_at)
                VALUES (@id, @designation, 'commander', @position, @deck, @oracle, @print, @at, @at)
                """,
                Uuid("id", Guid.NewGuid()),
                Uuid("designation", Guid.NewGuid()),
                new NpgsqlParameter("position", NpgsqlDbType.Integer) { Value = position },
                Uuid("deck", deck),
                Uuid("oracle", commander.OracleCardId),
                Uuid("print", commander.CatalogPrintId),
                Timestamp("at", Filler));
        }

        return deck;
    }

    /// <summary>Seeds <paramref name="count"/> collection copies of a print (or print-less copies) for a user.</summary>
    public async Task AddCopiesAsync(Guid owner, Guid? printId, int count)
    {
        for (var index = 0; index < count; index++)
        {
            await ExecuteAsync(
                """
                INSERT INTO public.cards (id, game, name, quantity, finish, condition, catalog_print_id, user_id, inserted_at, updated_at)
                VALUES (@id, 'mtg', 'Report Copy', 1, 'nonfoil', 'near_mint', @print, @owner, @at, @at)
                """,
                Uuid("id", Guid.NewGuid()),
                Uuid("print", printId),
                Uuid("owner", owner),
                Timestamp("at", Filler));
        }
    }

    /// <summary>
    /// Adds an Oracle card with <paramref name="payload"/> and one released gameplay print
    /// (a copy of Command Tower's 2011 CMD print) at <paramref name="priceUsd"/>, featured
    /// when <paramref name="featured"/>. Removed on dispose with everything referencing it.
    /// </summary>
    public async Task AddCardAsync(Guid oracleCardId, Guid printId, string name, string payload, decimal? priceUsd, bool featured)
    {
        _oracleCards.Add(oracleCardId);
        await ExecuteAsync(
            """
            INSERT INTO public.catalog_oracle_cards
                (id, game, provider, name, face_names, search_text, featured_print_id, print_count,
                 standard_family_print_count, payload, inserted_at, updated_at)
            VALUES (@id, 'mtg', 'scryfall', @name, '{}', lower(@name), NULL, 1, 0, @payload::jsonb, @at, @at)
            """,
            Uuid("id", oracleCardId),
            new NpgsqlParameter("name", NpgsqlDbType.Varchar) { Value = name },
            new NpgsqlParameter("payload", NpgsqlDbType.Text) { Value = payload },
            Timestamp("at", Filler));
        await CopyPrintAsync(TemplatePrint, printId, oracleCardId, name, priceUsd);
        if (featured)
        {
            await ExecuteAsync(
                "UPDATE public.catalog_oracle_cards SET featured_print_id = @print WHERE id = @id",
                Uuid("print", printId),
                Uuid("id", oracleCardId));
        }
    }

    /// <summary>
    /// Copies <paramref name="sourcePrintId"/> as a new print (of another Oracle card when
    /// given), at <paramref name="priceUsd"/>; dispose removes it.
    /// </summary>
    public async Task CopyPrintAsync(Guid sourcePrintId, Guid printId, Guid? oracleCardId = null, string? name = null, decimal? priceUsd = null)
    {
        _prints.Add(printId);
        await ExecuteAsync(
            """
            INSERT INTO public.catalog_prints
            SELECT (jsonb_populate_record(
                NULL::public.catalog_prints,
                to_jsonb(p) || jsonb_strip_nulls(jsonb_build_object(
                    'id', @print,
                    'variation_root_print_id', @print,
                    'oracle_card_id', @oracle,
                    'name', @name,
                    'collector_number', 'r' || @print::text))
                    || jsonb_build_object('price_usd', @price))).*
            FROM public.catalog_prints AS p
            WHERE p.id = @source
            """,
            Uuid("print", printId),
            Uuid("oracle", oracleCardId),
            new NpgsqlParameter("name", NpgsqlDbType.Varchar) { Value = (object?)name ?? DBNull.Value },
            new NpgsqlParameter("price", NpgsqlDbType.Numeric) { Value = (object?)priceUsd ?? DBNull.Value },
            Uuid("source", sourcePrintId));
    }

    /// <summary>
    /// Deletes Oracle cards and prints as a catalog replacement would, cascading to the deck
    /// rows that reference them (entries and commanders of a deleted card are removed; an
    /// exact print preference of a deleted print becomes null).
    /// </summary>
    public async Task DeleteCatalogRowsAsync(IReadOnlyList<Guid> oracleCardIds, IReadOnlyList<Guid> printIds)
    {
        await ExecuteAsync(
            "DELETE FROM public.catalog_prints WHERE id = ANY(@ids)",
            new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = printIds.ToArray() });
        await ExecuteAsync(
            "DELETE FROM public.catalog_oracle_cards WHERE id = ANY(@ids)",
            new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = oracleCardIds.ToArray() });
    }

    /// <summary>The workspace's request for a seeded deck, read back from its stored rows.</summary>
    public async Task<DeckReportRequest> ReadRequestAsync(Guid deckId)
    {
        await using var connection = new NpgsqlConnection(Fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);

        Guid owner;
        string format;
        await using (var command = new NpgsqlCommand("SELECT user_id, format FROM public.decks WHERE id = @id", connection))
        {
            command.Parameters.Add(Uuid("id", deckId));
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            Assert.True(await reader.ReadAsync(Cancellation));
            owner = reader.GetGuid(0);
            format = reader.GetString(1);
        }

        var entries = new List<DeckReportEntry>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT id, section, oracle_card_id, catalog_print_id, quantity, inserted_at
            FROM public.deck_entries WHERE deck_id = @id ORDER BY id
            """,
            connection))
        {
            command.Parameters.Add(Uuid("id", deckId));
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            while (await reader.ReadAsync(Cancellation))
            {
                entries.Add(new DeckReportEntry(
                    reader.GetGuid(0),
                    ParseSection(reader.GetString(1)),
                    reader.GetGuid(2),
                    reader.IsDBNull(3) ? null : reader.GetGuid(3),
                    reader.GetInt32(4),
                    new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc))));
            }
        }

        var commanders = new List<DeckCardReference>();
        await using (var command = new NpgsqlCommand(
            "SELECT oracle_card_id, catalog_print_id FROM public.deck_commanders WHERE deck_id = @id ORDER BY position",
            connection))
        {
            command.Parameters.Add(Uuid("id", deckId));
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            while (await reader.ReadAsync(Cancellation))
            {
                commanders.Add(new DeckCardReference(reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetGuid(1)));
            }
        }

        return new DeckReportRequest(owner, format, entries, commanders);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            // Users cascade to their decks, entries, commanders, and copies.
            await ExecuteAsync(
                "DELETE FROM public.users WHERE id = ANY(@ids)",
                new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = _users.ToArray() });
            await DeleteCatalogRowsAsync(_oracleCards, _prints);
        }
        finally
        {
            await _services.DisposeAsync();
            await _catalog.DisposeAsync();
        }
    }

    private static string SectionToken(DeckSection section) => section switch
    {
        DeckSection.Mainboard => "mainboard",
        DeckSection.Sideboard => "sideboard",
        DeckSection.Maybeboard => "maybeboard",
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, "Entries hold only the three entry sections.")
    };

    private static DeckSection ParseSection(string token) => token switch
    {
        "mainboard" => DeckSection.Mainboard,
        "sideboard" => DeckSection.Sideboard,
        "maybeboard" => DeckSection.Maybeboard,
        _ => throw new ArgumentOutOfRangeException(nameof(token), token, "Unknown entry section.")
    };

    private static NpgsqlParameter Uuid(string name, Guid? value) =>
        new(name, NpgsqlDbType.Uuid) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Timestamp(string name, DateTime value) =>
        new(name, NpgsqlDbType.Timestamp) { Value = DateTime.SpecifyKind(value, DateTimeKind.Unspecified) };

    private async Task ExecuteAsync(string sql, params NpgsqlParameter[] parameters)
    {
        await using var connection = new NpgsqlConnection(Fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    /// <summary>A collection whose shape row is absent, as the probe would observe it.</summary>
    private sealed class AbsentCollectionProbe : ICollectionStateProbe
    {
        public Task<CollectionStateResult> ObserveAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new CollectionStateResult(CollectionState.Absent, CollectionStateProbe.ShapeAbsentReason));
    }
}

/// <summary>Records each catalog card read and the identifiers it asked for.</summary>
internal sealed class RecordingCatalogDeckCards(ICatalogDeckCards inner, List<string> reads) : ICatalogDeckCards
{
    public List<(Guid[] OracleCardIds, Guid[] PrintIds)> Requests { get; } = [];

    public async Task<DeckCatalogCardsResult> GetAsync(
        IReadOnlyCollection<Guid> oracleCardIds,
        IReadOnlyCollection<Guid> printIds,
        CancellationToken cancellationToken)
    {
        reads.Add("catalog");
        Requests.Add(([.. oracleCardIds], [.. printIds]));
        return await inner.GetAsync(oracleCardIds, printIds, cancellationToken);
    }
}

/// <summary>Records each owned-copy count read, its owner and identifiers, and its answer.</summary>
internal sealed class RecordingOwnedCopyCounts(ICollectionOwnedCopyCounts inner, List<string> reads) : ICollectionOwnedCopyCounts
{
    public List<(Guid OwnerId, Guid[] OracleCardIds, CollectionOwnedCopyCountsResult Result)> Requests { get; } = [];

    public async Task<CollectionOwnedCopyCountsResult> GetOwnedCopyCountsAsync(
        Guid ownerId,
        IReadOnlyCollection<Guid> oracleCardIds,
        CancellationToken cancellationToken)
    {
        reads.Add("collection");
        var result = await inner.GetOwnedCopyCountsAsync(ownerId, oracleCardIds, cancellationToken);
        Requests.Add((ownerId, [.. oracleCardIds], result));
        return result;
    }
}
