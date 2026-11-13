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

    public static string GetRequiredPlatformMigrationsConnectionString(
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return configuration.GetConnectionString(PlatformMigrationsConnectionName)
            ?? throw new InvalidOperationException(
                $"ConnectionStrings:{PlatformMigrationsConnectionName} is required for migration mode.");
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
