namespace Grimoire.Server.Configuration;

public static class PersistenceConfiguration
{
    public const string PlatformConnectionName = "Platform";
    public const string PlatformMigrationsConnectionName = "PlatformMigrations";
    public const string LegacyCatalogConnectionName = "LegacyCatalog";
    public const string PlatformWebRoleKey = "Target:Platform:WebRole";

    public static string GetRequiredPlatformConnectionString(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return configuration.GetConnectionString(PlatformConnectionName)
            ?? throw new InvalidOperationException(
                $"ConnectionStrings:{PlatformConnectionName} is required.");
    }

    /// <summary>
    /// The DDL-owning migrator credential. Only migration mode reads it; web and
    /// inspection processes are not configured with it.
    /// </summary>
    public static string GetRequiredPlatformMigrationsConnectionString(
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var value = configuration.GetConnectionString(PlatformMigrationsConnectionName);
        return string.IsNullOrWhiteSpace(value)
            ? throw new MissingConnectionStringException(
                PlatformMigrationsConnectionName,
                "migration mode")
            : value;
    }

    public static string? GetLegacyCatalogConnectionString(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return configuration.GetConnectionString(LegacyCatalogConnectionName);
    }

    /// <summary>
    /// Optional PostgreSQL role that migration mode grants the target web privileges to
    /// after applying platform migrations. Unset means migration mode grants nothing.
    /// </summary>
    public static string? GetPlatformWebRole(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var value = configuration[PlatformWebRoleKey];
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}

/// <summary>
/// A required connection string is unset or blank. The message names the setting,
/// never a value.
/// </summary>
internal sealed class MissingConnectionStringException(string connectionName, string requiredBy) :
    InvalidOperationException($"ConnectionStrings:{connectionName} is required for {requiredBy}.")
{
    public string ConnectionName { get; } = connectionName;
}
