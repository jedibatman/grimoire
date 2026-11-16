using System.Globalization;

namespace Grimoire.Server.Configuration;

public static class PersistenceConfiguration
{
    public const string PlatformConnectionName = "Platform";
    public const string PlatformMigrationsConnectionName = "PlatformMigrations";
    public const string LegacyCatalogConnectionName = "LegacyCatalog";
    public const string LegacyIdentityInspectionConnectionName = "LegacyIdentityInspection";
    public const string PlatformWebRoleKey = "Target:Platform:WebRole";
    public const string ReadinessPollIntervalKey = "Target:Platform:ReadinessPollInterval";

    /// <summary>How often a pending web process rechecks its platform database.</summary>
    public static readonly TimeSpan DefaultReadinessPollInterval = TimeSpan.FromSeconds(5);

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
    /// The read-only connection of the identity inspection command. The target-database
    /// guard compares its server identity with the platform database's.
    /// </summary>
    public static string? GetLegacyIdentityInspectionConnectionString(
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return configuration.GetConnectionString(LegacyIdentityInspectionConnectionName);
    }

    /// <summary>
    /// The PostgreSQL role that migration mode grants the target web privileges to.
    /// Migration mode requires it, so the grants and their fact check never get skipped.
    /// </summary>
    public static string GetRequiredPlatformWebRole(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var value = configuration[PlatformWebRoleKey];
        return string.IsNullOrWhiteSpace(value)
            ? throw new MissingWebRoleException()
            : value;
    }

    public static TimeSpan GetReadinessPollInterval(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var value = configuration[ReadinessPollIntervalKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            return DefaultReadinessPollInterval;
        }

        return TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var interval) &&
               interval > TimeSpan.Zero
            ? interval
            : throw new InvalidOperationException(
                $"{ReadinessPollIntervalKey} must be a positive time span.");
    }
}

/// <summary>
/// Migration mode was started without <c>Target:Platform:WebRole</c>.
/// </summary>
internal sealed class MissingWebRoleException() :
    InvalidOperationException($"{PersistenceConfiguration.PlatformWebRoleKey} is required for migration mode.");

/// <summary>
/// A required connection string is unset or blank. The message names the setting,
/// never a value.
/// </summary>
internal sealed class MissingConnectionStringException(string connectionName, string requiredBy) :
    InvalidOperationException($"ConnectionStrings:{connectionName} is required for {requiredBy}.")
{
    public string ConnectionName { get; } = connectionName;
}
