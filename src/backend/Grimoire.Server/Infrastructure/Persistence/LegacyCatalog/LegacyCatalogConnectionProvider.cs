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

        var hardened = LegacyReadOnlyConnection.Create(
            connectionString,
            "ConnectionStrings:LegacyCatalog",
            "grimoire-target-legacy-catalog");

        return new LegacyCatalogConnectionProvider(
            hardened.DataSource,
            hardened.ConnectionIdentityHash);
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
}
