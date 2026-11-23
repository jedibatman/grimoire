using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>
/// A hardened read-only connection: read-only transactions by default, a refused
/// caller-supplied <c>Options</c> setting, error details and parameter logging off, no
/// multiplexing, and a fixed application name. The identity preflight reads through it.
/// </summary>
internal static class ReadOnlyConnection
{
    public const string RequiredOptions = "-c default_transaction_read_only=on";

    public static HardenedReadOnlyConnection Create(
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
                "the application owns the read-only session policy.");
        }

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

        return new HardenedReadOnlyConnection(dataSourceBuilder.Build());
    }
}

internal sealed record HardenedReadOnlyConnection(NpgsqlDataSource DataSource);
