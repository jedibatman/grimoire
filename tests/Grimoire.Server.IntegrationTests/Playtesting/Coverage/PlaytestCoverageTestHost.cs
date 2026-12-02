using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Decks.Construction;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.IntegrationTests.Playtesting.Readiness;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Playtesting.Coverage;

/// <summary>
/// The coverage tests' own PostgreSQL container: they add a synthetic unsupported commander to
/// the catalog and toggle the rules shape, so no other suite may share the database.
/// </summary>
[CollectionDefinition(Name)]
public sealed class PlaytestCoveragePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "playtesting-coverage-postgresql";
}

/// <summary>One <c>playtest-coverage</c> run: its exit code, both streams, and the events its provider logged.</summary>
internal sealed record CoverageRun(int ExitCode, string Output, string ErrorOutput, TestLogCollectorProvider Logs)
{
    /// <summary>The properties of every captured event with <paramref name="eventId"/>.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, object?>> Events(int eventId) =>
        [.. Logs.Entries.Where(entry => entry.EventId.Id == eventId).Select(static entry => entry.Properties)];

    /// <summary>The single captured event with <paramref name="eventId"/>.</summary>
    public IReadOnlyDictionary<string, object?> Event(int eventId) => Assert.Single(Events(eventId));

    /// <summary>The whole of standard output as one JSON document; any other text fails the parse.</summary>
    public JsonDocument Report() => JsonDocument.Parse(Output);
}

/// <summary>
/// The readiness host's prepared database (the catalog fixture, the deck supplement, the banlist
/// fixture, a clean Commander banlist, a completed ruleset, and a supported synthetic commander)
/// plus, once per database, the printless legendary "Political Commander", whose text no
/// provider authors. Decks are written through the readiness host's deck services; each run
/// resolves the production <see cref="PlaytestCoverageModeCommand"/> from a fresh provider built
/// for <see cref="RuntimeMode.PlaytestCoverage"/>, which parses, runs its own guard, and reports.
/// </summary>
internal sealed class PlaytestCoverageTestHost : IAsyncDisposable
{
    /// <summary>The synthetic unsupported commander.</summary>
    public static readonly Guid Political = Guid.Parse("e4000000-0000-4000-8000-000000000001");

    public const string PoliticalName = "Political Commander";

    public const string PoliticalText =
        "Each opponent votes for order or chaos. Goad each creature that attacks you.\n" +
        "Creatures you control get +1/+1 and have flying.\n{2}, Sacrifice this artifact: Draw a card.";

    /// <summary>The requirement codes the old coverage test expected for the political commander.</summary>
    public static readonly ImmutableArray<string> PoliticalCodes =
        ["capability_not_authored", "goad", "political_choice", "static_modifier", "activated_ability", "sacrifice", "card_draw"];

    private static readonly ConditionalWeakTable<PostgreSqlFixture, object> Prepared = new();
    private static readonly SemaphoreSlim PrepareGate = new(1, 1);

    private PlaytestCoverageTestHost(PlaytestReadinessTestHost readiness)
    {
        Readiness = readiness;
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>The readiness host: its deck services write the decks, its readiness prepares a start's table.</summary>
    public PlaytestReadinessTestHost Readiness { get; }

    public PostgreSqlFixture Fixture => Readiness.Fixture;

    public static async Task<PlaytestCoverageTestHost> CreateAsync(PostgreSqlFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var readiness = await PlaytestReadinessTestHost.CreateAsync(fixture);
        try
        {
            await PrepareAsync(fixture, Cancellation);

            // Again, now that the political commander is in the catalog.
            await TestSupportManifests.CoverCatalogAsync(readiness.Decks.Services, fixture, Cancellation);
            return new PlaytestCoverageTestHost(readiness);
        }
        catch
        {
            await readiness.DisposeAsync();
            throw;
        }
    }

    /// <summary>A new user with a known email, confirmed unless <paramref name="confirmed"/> is false, as the migration role.</summary>
    public async Task<(Guid Id, string Email)> NewUserAsync(bool confirmed = true)
    {
        var id = Guid.NewGuid();
        var email = $"coverage-{id:N}@example.test";
        await using var connection = new NpgsqlConnection(Fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
            VALUES (@id, @email, CASE WHEN @confirmed THEN now() END, now(), now())
            """,
            connection);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
        command.Parameters.AddWithValue("email", NpgsqlDbType.Text, email);
        command.Parameters.AddWithValue("confirmed", NpgsqlDbType.Boolean, confirmed);
        await command.ExecuteNonQueryAsync(Cancellation);
        return (id, email);
    }

    /// <summary>A valid Commander deck whose only blocker is its unsupported commander: the political commander and 99 Islands.</summary>
    public Task<Guid> PoliticalDeckAsync(Guid ownerId, string name) =>
        Readiness.DeckAsync(ownerId, name, Political, (DeckCards.Island, 99));

    /// <summary>A political human deck and three political opponents, in request order.</summary>
    public async Task<(Guid Human, ImmutableArray<Guid> Opponents)> PoliticalTableAsync(Guid ownerId, string prefix)
    {
        var human = await PoliticalDeckAsync(ownerId, prefix + " Human");
        ImmutableArray<Guid> opponents =
        [
            await PoliticalDeckAsync(ownerId, prefix + " Opponent A"),
            await PoliticalDeckAsync(ownerId, prefix + " Opponent B"),
            await PoliticalDeckAsync(ownerId, prefix + " Opponent C"),
        ];
        return (human, opponents);
    }

    /// <summary>The selected-table arguments, with a bare <c>--json</c> when asked.</summary>
    public static string[] TableArguments(string email, Guid human, IEnumerable<string> opponents, bool json = false) =>
    [
        "--user-email", email,
        "--human-deck-id", human.ToString("D"),
        .. opponents.SelectMany(static opponent => new[] { "--opponent-deck-id", opponent }),
        .. json ? new[] { "--json" } : [],
    ];

    public static string[] TableArguments(string email, Guid human, IEnumerable<Guid> opponents, bool json = false) =>
        TableArguments(email, human, opponents.Select(static id => id.ToString("D")), json);

    /// <summary>
    /// Runs the production mode delegate from a fresh <see cref="RuntimeMode.PlaytestCoverage"/>
    /// provider, after <paramref name="afterProduction"/> adjusts its registrations.
    /// </summary>
    public async Task<CoverageRun> RunAsync(Action<IServiceCollection>? afterProduction, params string[] arguments)
    {
        var logs = new TestLogCollectorProvider();
        // The readiness host's support manifest, so a run and the expectation decide alike. It is
        // constructed loaded, standing in for the load Program performs before it invokes the mode.
        var manifest = Readiness.SupportManifest;
        await using var services = ServerServices.Create(
            RuntimeMode.PlaytestCoverage,
            Fixture.ServerSettings(),
            logs,
            configure: collection => collection.AddSingleton<ICatalogSupportManifest>(manifest),
            afterProduction: afterProduction);
        await using var output = new StringWriter();
        await using var errorOutput = new StringWriter();
        var exitCode = await services
            .GetRequiredService<PlaytestCoverageModeCommand>()
            .Invoke(arguments, output, errorOutput, Cancellation);
        return new CoverageRun(exitCode, output.ToString(), errorOutput.ToString(), logs);
    }

    public Task<CoverageRun> RunAsync(params string[] arguments) => RunAsync(null, arguments);

    /// <summary>The row count of every base table outside the system schemas, by qualified name, read as the cluster administrator.</summary>
    public async Task<IReadOnlyDictionary<string, long>> RowCountsAsync()
    {
        await using var connection = new NpgsqlConnection(Fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        var tables = new List<string>();
        await using (var list = new NpgsqlCommand(
            """
            SELECT quote_ident(table_schema) || '.' || quote_ident(table_name)
            FROM information_schema.tables
            WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema')
            ORDER BY 1
            """,
            connection))
        await using (var reader = await list.ExecuteReaderAsync(Cancellation))
        {
            while (await reader.ReadAsync(Cancellation))
            {
                tables.Add(reader.GetString(0));
            }
        }

        var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            await using var count = new NpgsqlCommand($"SELECT count(*) FROM {table}", connection);
            counts[table] = (long)(await count.ExecuteScalarAsync(Cancellation))!;
        }

        Assert.NotEmpty(counts);
        return counts;
    }

    /// <summary>The database's row counts and full dump, for an unchanged-database comparison.</summary>
    public async Task<(IReadOnlyDictionary<string, long> Counts, string Dump)> StateAsync() =>
        (await RowCountsAsync(), await Fixture.DumpDatabaseAsync(Cancellation));

    /// <summary>The database holds exactly the rows and dump of <paramref name="before"/>.</summary>
    public async Task AssertUnchangedAsync((IReadOnlyDictionary<string, long> Counts, string Dump) before)
    {
        var (counts, dump) = await StateAsync();
        Assert.Equal(before.Counts, counts);
        Assert.Equal(before.Dump, dump);
    }

    public ValueTask DisposeAsync() => Readiness.DisposeAsync();

    private static async Task PrepareAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        await PrepareGate.WaitAsync(cancellationToken);
        try
        {
            if (Prepared.TryGetValue(fixture, out _))
            {
                return;
            }

            await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO public.catalog_oracle_cards (id, game, provider, name, search_text, payload, inserted_at, updated_at)
                VALUES (@id, 'mtg', 'scryfall', @name, lower(@name),
                        jsonb_build_object(
                            'layout', 'normal', 'name', @name, 'type_line', 'Legendary Creature — Human Advisor',
                            'mana_cost', '{2}{U}', 'cmc', 3.0, 'oracle_text', @text, 'power', '2', 'toughness', '3',
                            'keywords', '[]'::jsonb, 'color_identity', '["U"]'::jsonb,
                            'legalities', jsonb_build_object('commander', 'legal')),
                        TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00')
                """,
                connection);
            command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, Political);
            command.Parameters.AddWithValue("name", NpgsqlDbType.Text, PoliticalName);
            command.Parameters.AddWithValue("text", NpgsqlDbType.Text, PoliticalText);
            await command.ExecuteNonQueryAsync(cancellationToken);
            Prepared.Add(fixture, new object());
        }
        finally
        {
            PrepareGate.Release();
        }
    }
}
