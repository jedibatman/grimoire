using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Commands;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Playtesting.Commands;

/// <summary>
/// The ingest command PostgreSQL collection: one fixture container shared by the rules and
/// banlist ingest tests, each of which resets and migrates the database first.
/// </summary>
[CollectionDefinition(Name)]
public sealed class PlaytestCommandsPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "playtesting-commands-postgresql";
}

/// <summary>One command run: its exit code and what it wrote to each stream.</summary>
internal sealed record CommandRun(int ExitCode, string Output, string ErrorOutput)
{
    public string AllText => Output + "\n" + ErrorOutput;
}

/// <summary>
/// A production provider for a guarded web-role one-shot mode, <c>rules-ingest</c> or
/// <c>banlist-ingest</c>, with its own import directory, a log capture, an optional offline
/// handler for the rules URL client, an optional clock, and a recorder around the production
/// Catalog name lookup.
/// </summary>
internal sealed class PlaytestCommandHost : IAsyncDisposable
{
    private PlaytestCommandHost(ServiceProvider services, DirectoryInfo importDirectory, TestLogCollectorProvider logs, RecordingNameLookup names)
    {
        Services = services;
        ImportDirectory = importDirectory;
        Logs = logs;
        Names = names;
    }

    public ServiceProvider Services { get; }

    public DirectoryInfo ImportDirectory { get; }

    public TestLogCollectorProvider Logs { get; }

    /// <summary>Every lookup the banlist command made.</summary>
    public RecordingNameLookup Names { get; }

    /// <param name="fixture">The database.</param>
    /// <param name="mode">The runtime mode the provider is built for.</param>
    /// <param name="guarded">Whether the one-shot guard runs first and opens the write gate.</param>
    /// <param name="handler">The primary handler of the rules URL client; no network is ever used.</param>
    /// <param name="timeProvider">The clock, for the 30-second deadline.</param>
    /// <param name="importDirectory">Overrides the import directory setting; null leaves a fresh temporary directory.</param>
    /// <param name="configureImportDirectory">False leaves <c>Playtesting:ImportDirectory</c> unset.</param>
    public static async Task<PlaytestCommandHost> CreateAsync(
        PostgreSqlFixture fixture,
        RuntimeMode mode = RuntimeMode.RulesIngest,
        bool guarded = true,
        HttpMessageHandler? handler = null,
        TimeProvider? timeProvider = null,
        string? importDirectory = null,
        bool configureImportDirectory = true)
    {
        var directory = Directory.CreateTempSubdirectory("grimoire-playtest-imports-");
        var settings = fixture.ServerSettings();
        if (configureImportDirectory)
        {
            settings["Playtesting:ImportDirectory"] = importDirectory ?? directory.FullName;
        }

        var logs = new TestLogCollectorProvider();
        var names = new RecordingNameLookup();
        var services = ServerServices.Create(
            mode,
            settings,
            logs,
            timeProvider,
            afterProduction: collection =>
            {
                // Records the lookups around the production registration, so a test can show a
                // category entry is never looked up; the production lookup still answers.
                var production = collection.Single(static descriptor => descriptor.ServiceType == typeof(ICatalogOracleNameLookup));
                collection.Remove(production);
                collection.AddSingleton<ICatalogOracleNameLookup>(provider =>
                {
                    names.Inner = (ICatalogOracleNameLookup)ActivatorUtilities.CreateInstance(provider, production.ImplementationType!);
                    return names;
                });

                if (handler is not null)
                {
                    collection
                        .AddHttpClient(RulesSourceFetcher.HttpClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => handler);
                }
            });
        try
        {
            if (guarded)
            {
                await services.GetRequiredService<OneShotGuard>().RunAsync(TestContext.Current.CancellationToken);
            }

            return new PlaytestCommandHost(services, directory, logs, names);
        }
        catch
        {
            await services.DisposeAsync();
            directory.Delete(recursive: true);
            throw;
        }
    }

    /// <summary>Runs the production <see cref="RulesIngestModeCommand"/>: parse, guard, then ingest.</summary>
    public Task<CommandRun> RulesModeAsync(params string[] arguments) =>
        RunAsync(Services.GetRequiredService<RulesIngestModeCommand>().Invoke, arguments);

    /// <summary>Runs the production <see cref="BanlistIngestModeCommand"/>: parse, guard, then ingest.</summary>
    public Task<CommandRun> BanlistModeAsync(params string[] arguments) =>
        RunAsync(Services.GetRequiredService<BanlistIngestModeCommand>().Invoke, arguments);

    public Task<CommandRun> RulesAsync(params string[] arguments) =>
        RunAsync(Services.GetRequiredService<IRulesIngestCommand>().RunAsync, arguments);

    public Task<CommandRun> BanlistAsync(params string[] arguments) =>
        RunAsync(Services.GetRequiredService<IBanlistIngestCommand>().RunAsync, arguments);

    /// <summary>Writes <paramref name="content"/> as UTF-8 under the import directory and returns its full path.</summary>
    public string WriteImport(string name, string content) => WriteImport(name, Encoding.UTF8.GetBytes(content));

    public string WriteImport(string name, byte[] content)
    {
        var path = Path.Join(ImportDirectory.FullName, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        ImportDirectory.Delete(recursive: true);
    }

    private static async Task<CommandRun> RunAsync(
        Func<IReadOnlyList<string>, TextWriter, TextWriter, CancellationToken, Task<int>> command,
        string[] arguments)
    {
        await using var output = new StringWriter();
        await using var errorOutput = new StringWriter();
        var exitCode = await command(arguments, output, errorOutput, TestContext.Current.CancellationToken);
        return new CommandRun(exitCode, output.ToString(), errorOutput.ToString());
    }
}

/// <summary>Records every key batch the banlist command looks up, then asks the production lookup.</summary>
internal sealed class RecordingNameLookup : ICatalogOracleNameLookup
{
    public ConcurrentQueue<IReadOnlyList<string>> Calls { get; } = new();

    public ICatalogOracleNameLookup? Inner { get; set; }

    public Task<CatalogOracleNameLookupResult> LookupAsync(IReadOnlyCollection<string> nameKeys, CancellationToken cancellationToken)
    {
        Calls.Enqueue([.. nameKeys]);
        return Inner!.LookupAsync(nameKeys, cancellationToken);
    }
}

/// <summary>
/// An offline handler: each request is recorded and answered by <see cref="Respond"/>. The
/// default answers <c>200</c> with <see cref="Body"/>.
/// </summary>
internal sealed class FakeRulesHandler : HttpMessageHandler
{
    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    /// <summary>Completes when the first request arrives.</summary>
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public byte[] Body { get; set; } = [];

    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? Respond { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        Started.TrySetResult();
        if (Respond is { } respond)
        {
            return await respond(request, cancellationToken);
        }

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Body), RequestMessage = request };
    }
}

/// <summary>A body that serves <c>a</c> bytes up to <c>length</c> with no declared length, counting what was read.</summary>
internal sealed class CountingStream(long length) : Stream
{
    private long _served;

    public long Served => Interlocked.Read(ref _served);

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var remaining = length - Served;
        var read = (int)Math.Min(count, remaining);
        buffer.AsSpan(offset, read).Fill((byte)'a');
        Interlocked.Add(ref _served, read);
        return read;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>A body whose first read waits until it is cancelled.</summary>
internal sealed class StallingStream : Stream
{
    public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Reading.TrySetResult();
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>Arrangements and reads the ingest tests share.</summary>
internal static class PlaytestCommandsTestSupport
{
    /// <summary>The synthetic comprehensive rules text of the rulesets tests.</summary>
    public const string RulesFixture =
        """
        100. General
        100.1. These synthetic rules exist only for tests.
        100.1a A synthetic subrule keeps hierarchy parseable.
        903. Commander
        903.1. A synthetic Commander rule keeps format coverage traceable.

        """;

    /// <summary>
    /// Rule body text of <see cref="RulesFixture"/>: stored only in the rule text table, and
    /// never in a ruleset or entry row, a log, or command output.
    /// </summary>
    public static readonly string[] RuleBodies =
    [
        "These synthetic rules exist only for tests",
        "A synthetic subrule keeps hierarchy parseable",
        "A synthetic Commander rule keeps format coverage traceable"
    ];

    public static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static string Sha256(string text) => Sha256(Encoding.UTF8.GetBytes(text));

    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>A fresh database migrated by the production <c>migrate</c>, with no catalog rows.</summary>
    public static async Task ResetAndMigrateAsync(PostgreSqlFixture fixture)
    {
        await fixture.ResetAsync(Cancellation);
        await Grimoire.Server.IntegrationTests.Playtesting.Persistence.PlaytestingPersistenceTestSupport.MigrateAsync(fixture, Cancellation);
    }

    /// <summary>Inserts Magic Scryfall Oracle cards with these identifiers and names, as the migration role.</summary>
    public static Task InsertOracleCardsAsync(PostgreSqlFixture fixture, params (Guid Id, string Name)[] cards) =>
        fixture.ExecuteMigratorAsync(
            $"""
            INSERT INTO public.catalog_oracle_cards
                (id, game, provider, name, face_names, search_text, featured_print_id, print_count,
                 standard_family_print_count, payload, inserted_at, updated_at)
            VALUES
            {string.Join(",\n", cards.Select(static card =>
                $"('{card.Id}', 'mtg', 'scryfall', '{card.Name.Replace("'", "''", StringComparison.Ordinal)}', '{{}}', " +
                $"'{TextCaseMapping.Downcase(card.Name).Replace("'", "''", StringComparison.Ordinal)}', NULL, 0, 0, '{{}}', " +
                "TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00')"))}
            """,
            Cancellation);

    public static Task<long> CountAsync(PostgreSqlFixture fixture, string table) =>
        fixture.ScalarAdminAsync<long>($"SELECT count(*) FROM public.{table}", Cancellation);

    /// <summary>The row counts of the two ruleset tables, the rule text table, and the two banlist tables, in that order.</summary>
    public static async Task<long[]> CountsAsync(PostgreSqlFixture fixture) =>
    [
        await CountAsync(fixture, "mtg_rulesets"),
        await CountAsync(fixture, "mtg_rule_entries"),
        await CountAsync(fixture, "mtg_rule_texts"),
        await CountAsync(fixture, "mtg_banlist_snapshots"),
        await CountAsync(fixture, "mtg_banlist_entries")
    ];

    /// <summary>Every row of <paramref name="sql"/> as column-name to value maps, read as the cluster administrator.</summary>
    public static async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RowsAsync(PostgreSqlFixture fixture, string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        while (await reader.ReadAsync(Cancellation))
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                row[reader.GetName(index)] = await reader.IsDBNullAsync(index, Cancellation) ? null : reader.GetValue(index);
            }

            rows.Add(row);
        }

        return rows;
    }

    /// <summary>Runs <paramref name="sql"/> as the web role and returns the SQL state it failed with, or null.</summary>
    public static async Task<string?> WebRoleSqlStateAsync(PostgreSqlFixture fixture, string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.WebConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        try
        {
            await command.ExecuteNonQueryAsync(Cancellation);
            return null;
        }
        catch (PostgresException exception)
        {
            return exception.SqlState;
        }
    }

    /// <summary>
    /// Takes every permission from <paramref name="path"/>, and skips the test when this user
    /// can still open it (Windows, or a user that reads any file).
    /// </summary>
    public static void MakeUnreadable(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes make the file unreadable.");
            return;
        }

        File.SetUnixFileMode(path, UnixFileMode.None);
        try
        {
            using var stream = File.OpenRead(path);
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Skip("This user reads files whatever their mode.");
    }

    /// <summary>Every captured log entry of <paramref name="eventId"/>.</summary>
    public static IReadOnlyList<CapturedLogEntry> Events(TestLogCollectorProvider logs, int eventId) =>
        [.. logs.Entries.Where(entry => entry.EventId.Id == eventId)];

    /// <summary>No captured log entry, and no command output, contains any of <paramref name="values"/>.</summary>
    public static void AssertNothingCarries(TestLogCollectorProvider logs, IEnumerable<CommandRun> runs, params string[] values)
    {
        var texts = logs.Entries.Select(static entry => entry.SearchableText).Concat(runs.Select(static run => run.AllText)).ToArray();
        Assert.NotEmpty(texts);
        foreach (var value in values)
        {
            Assert.All(texts, text => Assert.DoesNotContain(value, text, StringComparison.OrdinalIgnoreCase));
        }
    }
}
