using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>
/// The hardening every connection to a preserved legacy database receives: read-only
/// transactions by default, a refused caller-supplied <c>Options</c> setting, error
/// details and parameter logging off, no multiplexing, and a fixed application name.
/// The identity hash covers host, port, database, and username, never the password.
/// </summary>
internal static class LegacyReadOnlyConnection
{
    public const string RequiredOptions = "-c default_transaction_read_only=on";

    public static HardenedLegacyConnection Create(
        string connectionString,
        string settingName,
        string applicationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingName);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);

        var connection = new NpgsqlConnectionStringBuilder(connectionString);

        if (!string.IsNullOrWhiteSpace(connection.Options))
        {
            throw new InvalidOperationException(
                $"{settingName} must not supply PostgreSQL Options; " +
                "the target owns the read-only session policy.");
        }

        var identityHash = HashConnectionIdentity(connection, settingName);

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
        connection.ApplicationName = applicationName;

        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connection.ConnectionString);
        dataSourceBuilder.EnableParameterLogging(false);

        return new HardenedLegacyConnection(dataSourceBuilder.Build(), identityHash);
    }

    private static string HashConnectionIdentity(
        NpgsqlConnectionStringBuilder connection,
        string settingName)
    {
        if (string.IsNullOrWhiteSpace(connection.Host) ||
            string.IsNullOrWhiteSpace(connection.Database) ||
            string.IsNullOrWhiteSpace(connection.Username))
        {
            throw new InvalidOperationException(
                $"{settingName} requires host, database, and username.");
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

internal sealed record HardenedLegacyConnection(
    NpgsqlDataSource DataSource,
    string ConnectionIdentityHash);
