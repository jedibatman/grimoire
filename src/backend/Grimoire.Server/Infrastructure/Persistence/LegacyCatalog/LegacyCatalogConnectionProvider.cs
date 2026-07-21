using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;

public interface ILegacyCatalogConnectionProvider
{
    bool IsConfigured { get; }

    string? ConnectionIdentityHash { get; }

    NpgsqlDataSource? DataSource { get; }

    NpgsqlDataSource GetRequiredDataSource();
}

public sealed class LegacyCatalogConnectionProvider :
    ILegacyCatalogConnectionProvider,
    IAsyncDisposable
{
    private const string RequiredOptions = "-c default_transaction_read_only=on";

    private LegacyCatalogConnectionProvider(
        NpgsqlDataSource? dataSource,
        string? connectionIdentityHash)
    {
        DataSource = dataSource;
        ConnectionIdentityHash = connectionIdentityHash;
    }

    public bool IsConfigured => DataSource is not null;

    public string? ConnectionIdentityHash { get; }

    public NpgsqlDataSource? DataSource { get; }

    public static LegacyCatalogConnectionProvider Create(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return new LegacyCatalogConnectionProvider(null, null);
        }

        var connection = new NpgsqlConnectionStringBuilder(connectionString);

        if (!string.IsNullOrWhiteSpace(connection.Options))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:LegacyCatalog must not supply PostgreSQL Options; " +
                "the target owns the read-only session policy.");
        }

        var identityHash = HashConnectionIdentity(connection);

        connection.Options = RequiredOptions;
        if (connection.Host?.Contains(',', StringComparison.Ordinal) is true)
        {
            connection.TargetSessionAttributes = "read-only";
        }
        else
        {
            connection.Remove("Target Session Attributes");
        }
        connection.IncludeErrorDetail = false;
        connection.LogParameters = false;
        connection.Multiplexing = false;
        connection.ApplicationName = "grimoire-target-legacy-catalog";

        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        dataSourceBuilder.EnableParameterLogging(false);

        return new LegacyCatalogConnectionProvider(dataSourceBuilder.Build(), identityHash);
    }

    public NpgsqlDataSource GetRequiredDataSource()
    {
        return DataSource ?? throw new InvalidOperationException(
            "ConnectionStrings:LegacyCatalog is not configured.");
    }

    public async ValueTask DisposeAsync()
    {
        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    private static string HashConnectionIdentity(NpgsqlConnectionStringBuilder connection)
    {
        if (string.IsNullOrWhiteSpace(connection.Host) ||
            string.IsNullOrWhiteSpace(connection.Database) ||
            string.IsNullOrWhiteSpace(connection.Username))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:LegacyCatalog requires host, database, and username.");
        }

        var canonicalIdentity = string.Join(
            '\n',
            $"host={NormalizeHosts(connection.Host)}",
            $"port={connection.Port}",
            $"database={connection.Database.Trim().ToLowerInvariant()}",
            $"username={connection.Username.Trim().ToLowerInvariant()}");

        return Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(canonicalIdentity)))
            .ToLowerInvariant();
    }

    private static string NormalizeHosts(string hosts)
    {
        return string.Join(
            ',',
            hosts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static host => host.ToLowerInvariant()));
    }
}
