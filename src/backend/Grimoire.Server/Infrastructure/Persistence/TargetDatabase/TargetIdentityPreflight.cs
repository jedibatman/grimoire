namespace Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

/// <summary>
/// <c>migrate --print-database-identity</c>: reads the server identity and database name
/// of the migration connection's database and prints <c>&lt;server-identity&gt;:&lt;database&gt;</c>.
/// It uses the hardened read-only connection (read-only transactions, no caller Options)
/// and the per-statement read-only command policy, runs no migrations, refuses nothing,
/// and writes nothing, so it works on any reachable database, a restored one included.
/// </summary>
public static class TargetIdentityPreflight
{
    public const string ApplicationName = "grimoire-identity-preflight";

    public static async Task<TargetDatabaseIdentity> RunAsync(
        string connectionString,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(output);

        var hardened = ReadOnlyConnection.Create(
            connectionString,
            "ConnectionStrings:PlatformMigrations",
            ApplicationName);
        await using var dataSource = hardened.DataSource;
        await using var session = await ReadOnlyTransactionSession.BeginAsync(
            dataSource,
            cancellationToken);

        var identity = await TargetDatabaseIdentity.TryReadAsync(session.Reader, cancellationToken)
            ?? throw new TargetDatabaseRefusedException(
                TargetDatabaseRefusalReasons.IdentityUnreadable,
                "server_identity");

        await output.WriteLineAsync(identity.Value.AsMemory(), cancellationToken);
        await output.FlushAsync(cancellationToken);
        return identity;
    }
}
