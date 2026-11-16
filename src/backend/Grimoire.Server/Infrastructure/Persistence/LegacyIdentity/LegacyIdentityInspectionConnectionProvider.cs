using Grimoire.Server.Configuration;
using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

/// <summary>
/// The dedicated <c>ConnectionStrings:LegacyIdentityInspection</c> connection to the
/// preserved database, with the legacy-catalog hardening. Only the
/// <c>inspect-legacy-identity</c> mode opens it.
/// </summary>
public sealed class LegacyIdentityInspectionConnectionProvider : IAsyncDisposable, IDisposable
{
    public const string ApplicationName = "grimoire-target-legacy-identity-inspection";

    private LegacyIdentityInspectionConnectionProvider(
        NpgsqlDataSource? dataSource,
        string? connectionIdentityHash)
    {
        DataSource = dataSource;
        ConnectionIdentityHash = connectionIdentityHash;
    }

    public bool IsConfigured => DataSource is not null;

    /// <summary>A SHA-256 over host, port, database, and username; never the password.</summary>
    public string? ConnectionIdentityHash { get; }

    public NpgsqlDataSource? DataSource { get; }

    public static LegacyIdentityInspectionConnectionProvider Create(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return new LegacyIdentityInspectionConnectionProvider(null, null);
        }

        var hardened = LegacyReadOnlyConnection.Create(
            connectionString,
            $"ConnectionStrings:{PersistenceConfiguration.LegacyIdentityInspectionConnectionName}",
            ApplicationName);

        return new LegacyIdentityInspectionConnectionProvider(
            hardened.DataSource,
            hardened.ConnectionIdentityHash);
    }

    public NpgsqlDataSource GetRequiredDataSource()
    {
        return DataSource ?? throw new MissingConnectionStringException(
            PersistenceConfiguration.LegacyIdentityInspectionConnectionName,
            "identity inspection mode");
    }

    public async ValueTask DisposeAsync()
    {
        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    public void Dispose()
    {
        DataSource?.Dispose();
        GC.SuppressFinalize(this);
    }
}
