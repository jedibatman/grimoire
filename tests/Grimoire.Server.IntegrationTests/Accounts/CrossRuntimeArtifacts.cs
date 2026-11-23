using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.WebUtilities;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// Synthetic Phoenix and Boruta artifacts in their real formats (design Decision 14):
/// Plug-signed cookies, the raw session token and SHA-256 magic-link digest that
/// <c>phx.gen.auth</c> keeps in <c>users_tokens</c>, opaque Boruta tokens, and a compact
/// RS512 JWS signed by a key the target never provisioned.
/// </summary>
internal static class CrossRuntimeArtifacts
{
    /// <summary>Phoenix's Plug session cookie (<c>GrimoireWeb.Endpoint</c>).</summary>
    public const string PhoenixSessionCookie = "_grimoire_key";

    /// <summary>Phoenix's signed remember-me cookie (<c>GrimoireWeb.UserAuth</c>).</summary>
    public const string PhoenixRememberMeCookie = "_grimoire_web_user_remember_me";

    /// <summary>32 random bytes, as <c>phx.gen.auth</c> builds session and email tokens.</summary>
    public static byte[] RandomToken() => RandomNumberGenerator.GetBytes(32);

    public static string Base64Url(byte[] value) => WebEncoders.Base64UrlEncode(value);

    /// <summary>
    /// A <c>Plug.Crypto.MessageVerifier</c> HS256 value: <c>SFMyNTY</c>, the base64url
    /// External Term Format payload, and an HMAC under a Phoenix-side secret.
    /// </summary>
    public static string PlugSigned(byte[] termToBinary)
    {
        const string protectedHeader = "SFMyNTY";
        var payload = Base64Url(termToBinary);
        var signature = HMACSHA256.HashData(
            RandomNumberGenerator.GetBytes(64),
            Encoding.ASCII.GetBytes($"{protectedHeader}.{payload}"));
        return $"{protectedHeader}.{payload}.{Base64Url(signature)}";
    }

    /// <summary>The session map <c>%{"user_token" => token}</c> in External Term Format.</summary>
    public static byte[] SessionTerm(byte[] userToken)
    {
        using var term = new MemoryStream();
        term.WriteByte(131);
        term.WriteByte(116); // MAP_EXT
        WriteInt32(term, 1);
        WriteBinary(term, Encoding.ASCII.GetBytes("user_token"));
        WriteBinary(term, userToken);
        return term.ToArray();
    }

    /// <summary>A bare binary in External Term Format, as the signed remember-me cookie holds.</summary>
    public static byte[] BinaryTerm(byte[] value)
    {
        using var term = new MemoryStream();
        term.WriteByte(131);
        WriteBinary(term, value);
        return term.ToArray();
    }

    /// <summary>A compact RS512 JWS over <paramref name="headerJson"/> and <paramref name="payloadJson"/>.</summary>
    public static string SignRs512(RSA key, string headerJson, string payloadJson)
    {
        var input = $"{Base64Url(Encoding.UTF8.GetBytes(headerJson))}.{Base64Url(Encoding.UTF8.GetBytes(payloadJson))}";
        var signature = key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1);
        return $"{input}.{Base64Url(signature)}";
    }

    private static void WriteBinary(Stream term, byte[] value)
    {
        term.WriteByte(109); // BINARY_EXT
        WriteInt32(term, value.Length);
        term.Write(value);
    }

    private static void WriteInt32(Stream term, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        term.Write(buffer);
    }
}

/// <summary>
/// The SQL capture of design Decision 19's Slice 7 bullet. <c>pg_stat_statements</c>
/// lives in the <c>postgres</c> database, so the target database's <c>public</c> schema
/// gains no object; it is reset and read there, counting only statements whose role is
/// the web role and whose database is the target database. The table counters of
/// <c>users_tokens</c> and every <c>oauth_</c> table back it up: they also see access
/// that is not a top-level statement, such as a cascade.
/// </summary>
internal sealed class PhoenixAccessCapture(PostgreSqlFixture fixture)
{
    /// <summary>
    /// Every counter a read, write, or index use of a table moves. The block counters see
    /// any heap or index page touched, even by a nested or cascaded statement, and the
    /// live and dead tuple estimates see a <c>TRUNCATE</c>, which moves no other counter.
    /// </summary>
    private const string CountersSql = """
        SELECT tables.relname,
               concat_ws(',',
                   tables.seq_scan, tables.seq_tup_read,
                   coalesce(tables.idx_scan, 0), coalesce(tables.idx_tup_fetch, 0),
                   tables.n_tup_ins, tables.n_tup_upd, tables.n_tup_del, tables.n_tup_hot_upd,
                   tables.n_live_tup, tables.n_dead_tup,
                   io.heap_blks_read, io.heap_blks_hit,
                   coalesce(io.idx_blks_read, 0), coalesce(io.idx_blks_hit, 0),
                   coalesce(io.toast_blks_read, 0), coalesce(io.toast_blks_hit, 0))
        FROM pg_catalog.pg_stat_user_tables AS tables
        JOIN pg_catalog.pg_statio_user_tables AS io USING (relid)
        WHERE tables.schemaname = 'public'
          AND (tables.relname = 'users_tokens' OR left(tables.relname, 6) = 'oauth_')
        ORDER BY tables.relname
        """;

    private const string StatementsSql = $"""
        SELECT statements.query
        FROM pg_stat_statements AS statements
        WHERE statements.userid = (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = '{PostgreSqlFixture.TargetWeb}')
          AND statements.dbid = (SELECT oid FROM pg_catalog.pg_database WHERE datname = '{PostgreSqlFixture.TargetDatabase}')
        """;

    /// <summary>The Phoenix tables whose access the capture forbids.</summary>
    public static readonly string[] PhoenixTables =
    [
        "public.users_tokens",
        "public.oauth_clients",
        "public.oauth_scopes",
        "public.oauth_clients_scopes",
        "public.oauth_tokens"
    ];

    private string PostgresConnectionString => new NpgsqlConnectionStringBuilder(fixture.TargetAdminConnectionString)
    {
        Database = "postgres"
    }.ConnectionString;

    public Task CreateExtensionAsync(CancellationToken cancellationToken)
    {
        return ExecuteOnPostgresAsync("CREATE EXTENSION IF NOT EXISTS pg_stat_statements;", cancellationToken);
    }

    public Task DropExtensionAsync(CancellationToken cancellationToken)
    {
        return ExecuteOnPostgresAsync("DROP EXTENSION IF EXISTS pg_stat_statements;", cancellationToken);
    }

    public Task ResetStatementsAsync(CancellationToken cancellationToken)
    {
        return ExecuteOnPostgresAsync("SELECT pg_stat_statements_reset();", cancellationToken);
    }

    /// <summary>The web role's statements in the target database since the last reset, as normalized text.</summary>
    public async Task<IReadOnlyList<string>> ReadWebStatementsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(PostgresConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(StatementsSql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var statements = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            // A NULL text (an unreadable query-text file, or a reader without the privilege
            // to see it) would hide whatever the statement named.
            Assert.False(reader.IsDBNull(0), "pg_stat_statements returned a web statement with no query text.");
            statements.Add(reader.GetString(0));
        }

        return statements;
    }

    /// <summary>Entries evicted since the last reset; an evicted entry could have held a hit.</summary>
    public async Task<long> ReadDeallocationsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(PostgresConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT dealloc FROM pg_stat_statements_info;", connection);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// The Phoenix tables' counters, read in a fresh connection, so a fresh transaction
    /// and a fresh statistics snapshot. Callers first wait for every web backend to exit,
    /// which flushes its pending counters.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> ReadCountersAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(CountersSql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var counters = new SortedDictionary<string, string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            counters[reader.GetString(0)] = reader.GetString(1);
        }

        Assert.Equal(PhoenixTables.Length, counters.Count);
        return counters;
    }

    /// <summary>
    /// Waits until no other client remains on the target database and, once web has
    /// stopped (<paramref name="webStopped"/>), no backend of the web role remains anywhere
    /// in the cluster. A backend flushes its pending table counters as it exits, so after
    /// this a fresh read sees every access, the administrator's seeding included. While
    /// web runs, its own backends are left alone.
    /// <para>
    /// An idle pooled connection keeps its backend open, so each poll first closes every
    /// idle pooled connection in the process. It polls every 250 ms so that the clearing
    /// does not churn other collections' pools.
    /// </para>
    /// </summary>
    public async Task WaitForIdleAsync(bool webStopped, CancellationToken cancellationToken)
    {
        var condition = webStopped
            ? $"usename = '{PostgreSqlFixture.TargetWeb}' OR datname = '{PostgreSqlFixture.TargetDatabase}'"
            : $"datname = '{PostgreSqlFixture.TargetDatabase}' AND usename <> '{PostgreSqlFixture.TargetWeb}'";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        while (true)
        {
            NpgsqlConnection.ClearAllPools();
            await using (var connection = new NpgsqlConnection(PostgresConnectionString))
            {
                await connection.OpenAsync(limit.Token);
                await using var command = new NpgsqlCommand(
                    $"SELECT count(*) FROM pg_catalog.pg_stat_activity WHERE {condition}",
                    connection);
                if ((long)(await command.ExecuteScalarAsync(limit.Token))! == 0)
                {
                    return;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), limit.Token);
        }
    }

    /// <summary>
    /// Waits for web and every other client to leave, then reads both sides of the
    /// capture against <paramref name="baseline"/>: the statements that name a Phoenix
    /// table, and the Phoenix tables whose counters moved.
    /// </summary>
    public async Task<PhoenixAccessReport> ReadAsync(
        IReadOnlyDictionary<string, string> baseline,
        CancellationToken cancellationToken)
    {
        await WaitForIdleAsync(webStopped: true, cancellationToken);
        Assert.Equal(0L, await ReadDeallocationsAsync(cancellationToken));
        var statements = await ReadWebStatementsAsync(cancellationToken);
        var counters = await ReadCountersAsync(cancellationToken);
        return new PhoenixAccessReport(
            statements,
            [.. statements.Where(NamesAPhoenixTable)],
            [.. counters
                .Where(entry => !baseline.TryGetValue(entry.Key, out var before) || before != entry.Value)
                .Select(static entry => entry.Key)]);
    }

    /// <summary>A statement names <c>users_tokens</c> or an <c>oauth_</c> object, quoted or not.</summary>
    public static bool NamesAPhoenixTable(string statement)
    {
        return statement.Contains("users_tokens", StringComparison.OrdinalIgnoreCase) ||
            statement.Contains("oauth_", StringComparison.OrdinalIgnoreCase);
    }

    private async Task ExecuteOnPostgresAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(PostgresConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>What the capture saw: every web statement, those naming a Phoenix table, and the Phoenix tables whose counters moved.</summary>
internal sealed record PhoenixAccessReport(
    IReadOnlyList<string> WebStatements,
    IReadOnlyList<string> StatementHits,
    IReadOnlyList<string> CounterChanges)
{
    public bool IsClean => StatementHits.Count == 0 && CounterChanges.Count == 0;

    public string Describe()
    {
        return $"statement hits: [{string.Join(" | ", StatementHits)}]; counters moved: [{string.Join(", ", CounterChanges)}]";
    }
}
