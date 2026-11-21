using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

namespace Grimoire.Server.Infrastructure.Persistence;

public enum TargetRuntimeMode
{
    Web,
    Migrate,
    InspectLegacyIdentity,

    /// <summary>
    /// <c>promote-admin --email &lt;address&gt;</c>: grants internal-administrator status
    /// to an existing confirmed user, behind the target-database guard, as the web role.
    /// </summary>
    PromoteAdmin,

    /// <summary>
    /// <c>worker</c>: the Operations job worker (migrate-catalog-ingestion-operations design
    /// Decision 5). The same host and image as web, with web's guard policy and readiness
    /// gate, as the web role; it maps no endpoint, listens on no port, and runs no web
    /// hosted service.
    /// </summary>
    Worker,

    /// <summary>
    /// <c>catalog-bootstrap [--force]</c>: imports the committed seed bundle inline, behind
    /// the target-database guard, as the web role, with no job row
    /// (migrate-catalog-ingestion-operations design Decision 8). It runs no hosted work and
    /// never starts the job scheduler.
    /// </summary>
    CatalogBootstrap,

    /// <summary>
    /// <c>catalog-seed-refresh --output &lt;dir&gt;</c>: the host-only development command that
    /// regenerates a seed bundle from Scryfall (design Decision 8). It builds no web host and
    /// resolves no database.
    /// </summary>
    CatalogSeedRefresh,

    /// <summary>
    /// <c>catalog-sync [--force] [--from-file &lt;path&gt;] [--sets-from-file &lt;path&gt;]</c>:
    /// validates and enqueues one snapshot refresh job, behind the target-database guard, as
    /// the web role, then prints its summary (design Decision 12). It never runs the import
    /// and never starts the job scheduler.
    /// </summary>
    CatalogSync,

    /// <summary>
    /// <c>jobs list [--queue &lt;queue&gt;] [--state &lt;state&gt;]</c>, <c>jobs retry &lt;id&gt;</c>,
    /// <c>jobs cancel &lt;id&gt;</c>, and <c>jobs run-schedule &lt;name&gt;</c>: reads recent jobs,
    /// recovers a catalog or pricing refresh job with actor <c>cli</c>, or fires one registered
    /// schedule through Quartz's <c>TriggerJob</c> for a worker to run, behind the target-database
    /// guard, as the web role (design Decision 12). It never starts the job scheduler.
    /// </summary>
    Jobs
}

public static class TargetRuntimeModeParser
{
    public static TargetRuntimeMode Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || arguments[0].StartsWith('-'))
        {
            return TargetRuntimeMode.Web;
        }

        if (arguments[0].Equals("web", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.Web;
        }

        if (arguments[0].Equals("migrate", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.Migrate;
        }

        if (arguments[0].Equals("inspect-legacy-identity", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.InspectLegacyIdentity;
        }

        if (arguments[0].Equals("promote-admin", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.PromoteAdmin;
        }

        if (arguments[0].Equals("worker", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.Worker;
        }

        if (arguments[0].Equals("catalog-bootstrap", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.CatalogBootstrap;
        }

        if (arguments[0].Equals("catalog-seed-refresh", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.CatalogSeedRefresh;
        }

        if (arguments[0].Equals("catalog-sync", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.CatalogSync;
        }

        if (arguments[0].Equals("jobs", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.Jobs;
        }

        throw new InvalidOperationException(
            "The first positional argument must be web, migrate, worker, inspect-legacy-identity, promote-admin, catalog-bootstrap, catalog-seed-refresh, catalog-sync, or jobs.");
    }

    public static string[] HostArguments(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || arguments[0].StartsWith('-'))
        {
            return [.. arguments];
        }

        _ = Parse(arguments);
        return [.. arguments.Skip(1)];
    }
}

/// <summary>
/// The <c>promote-admin</c> flags. <c>--email</c> is parsed and removed before the host
/// sees its arguments, so the address never becomes a configuration value. Usage
/// errors name only the flag, never the value.
/// </summary>
public sealed record TargetPromoteAdminArguments(string Email)
{
    public const string EmailFlag = "--email";

    /// <summary>
    /// Splits <c>--email &lt;address&gt;</c> or <c>--email=&lt;address&gt;</c> from the
    /// host arguments. The flag is required, takes a non-blank value, and may appear once.
    /// </summary>
    public static TargetPromoteAdminArguments Parse(
        IReadOnlyList<string> arguments,
        out string[] hostArguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        string? email = null;
        var remaining = new List<string>(arguments.Count);

        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            var separator = argument.IndexOf('=', StringComparison.Ordinal);
            var flag = separator < 0 ? argument : argument[..separator];
            if (!string.Equals(flag, EmailFlag, StringComparison.OrdinalIgnoreCase))
            {
                remaining.Add(argument);
                continue;
            }

            if (email is not null)
            {
                throw new TargetUsageException($"{EmailFlag} may appear once.");
            }

            string? value;
            if (separator >= 0)
            {
                value = argument[(separator + 1)..];
            }
            else if (index + 1 < arguments.Count && !arguments[index + 1].StartsWith('-'))
            {
                value = arguments[++index];
            }
            else
            {
                value = null;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new TargetUsageException($"{EmailFlag} requires an address.");
            }

            email = value;
        }

        hostArguments = [.. remaining];
        return email is null
            ? throw new TargetUsageException($"promote-admin requires {EmailFlag} <address>.")
            : new TargetPromoteAdminArguments(email);
    }

    /// <summary>The address is never printed, even when the record is.</summary>
    public override string ToString()
    {
        return nameof(TargetPromoteAdminArguments);
    }
}
