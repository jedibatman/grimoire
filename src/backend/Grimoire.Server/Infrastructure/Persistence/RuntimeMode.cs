using Grimoire.Server.Infrastructure.Persistence.Database;

namespace Grimoire.Server.Infrastructure.Persistence;

public enum RuntimeMode
{
    Web,
    Migrate,

    /// <summary>
    /// <c>promote-admin --email &lt;address&gt;</c>: grants internal-administrator status
    /// to an existing confirmed user, behind the database guard, as the web role.
    /// </summary>
    PromoteAdmin,

    /// <summary>
    /// <c>worker</c>: the Operations job worker. The same host and image as web, with web's
    /// guard policy and readiness gate, as the web role; it maps no endpoint, listens on no port,
    /// and runs no web
    /// hosted service.
    /// </summary>
    Worker,

    /// <summary>
    /// <c>catalog-bootstrap [--force]</c>: imports the committed seed bundle inline, behind
    /// the database guard, as the web role, with no job row. It runs no hosted work and
    /// never starts the job scheduler.
    /// </summary>
    CatalogBootstrap,

    /// <summary>
    /// <c>catalog-seed-refresh --output &lt;dir&gt;</c>: the host-only development command that
    /// regenerates a seed bundle from Scryfall. It builds no web host and
    /// resolves no database.
    /// </summary>
    CatalogSeedRefresh,

    /// <summary>
    /// <c>catalog-sync [--force] [--from-file &lt;path&gt;] [--sets-from-file &lt;path&gt;]</c>:
    /// validates and enqueues one snapshot refresh job, behind the database guard, as
    /// the web role, then prints its summary. It never runs the import
    /// and never starts the job scheduler.
    /// </summary>
    CatalogSync,

    /// <summary>
    /// <c>jobs list [--queue &lt;queue&gt;] [--state &lt;state&gt;]</c>, <c>jobs retry &lt;id&gt;</c>,
    /// <c>jobs cancel &lt;id&gt;</c>, and <c>jobs run-schedule &lt;name&gt;</c>: reads recent jobs,
    /// recovers a catalog or pricing refresh job with actor <c>cli</c>, or fires one registered
    /// schedule through Quartz's <c>TriggerJob</c> for a worker to run, behind the database
    /// guard, as the web role. It never starts the job scheduler.
    /// </summary>
    Jobs,

    /// <summary>
    /// <c>grant-analytics --email &lt;address&gt;</c>: sets the <c>premium</c> product tier on
    /// an existing user in any confirmation state, behind the database guard, as the web role.
    /// </summary>
    GrantAnalytics
}

public static class RuntimeModeParser
{
    public static RuntimeMode Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || arguments[0].StartsWith('-'))
        {
            return RuntimeMode.Web;
        }

        if (arguments[0].Equals("web", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeMode.Web;
        }

        if (arguments[0].Equals("migrate", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeMode.Migrate;
        }

        if (arguments[0].Equals("promote-admin", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeMode.PromoteAdmin;
        }

        if (arguments[0].Equals("grant-analytics", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeMode.GrantAnalytics;
        }

        if (arguments[0].Equals("worker", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeMode.Worker;
        }

        if (arguments[0].Equals("catalog-bootstrap", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeMode.CatalogBootstrap;
        }

        if (arguments[0].Equals("catalog-seed-refresh", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeMode.CatalogSeedRefresh;
        }

        if (arguments[0].Equals("catalog-sync", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeMode.CatalogSync;
        }

        if (arguments[0].Equals("jobs", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeMode.Jobs;
        }

        throw new InvalidOperationException(
            "The first positional argument must be web, migrate, worker, promote-admin, grant-analytics, catalog-bootstrap, catalog-seed-refresh, catalog-sync, or jobs.");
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
/// The <c>--email</c> flag of the user one-shot modes, <c>promote-admin</c> and
/// <c>grant-analytics</c>. It is parsed and removed before the host sees its arguments, so
/// the address never becomes a configuration value. Usage errors name only the command and
/// the flag, never the value.
/// </summary>
public sealed record PromoteAdminArguments(string Email)
{
    public const string EmailFlag = "--email";
    public const string PromoteAdminCommand = "promote-admin";
    public const string GrantAnalyticsCommand = "grant-analytics";

    /// <summary>The <c>promote-admin</c> flags; see <see cref="Parse(string, IReadOnlyList{string}, out string[])"/>.</summary>
    public static PromoteAdminArguments Parse(
        IReadOnlyList<string> arguments,
        out string[] hostArguments) =>
        Parse(PromoteAdminCommand, arguments, out hostArguments);

    /// <summary>
    /// Splits <c>--email &lt;address&gt;</c> or <c>--email=&lt;address&gt;</c> from the
    /// host arguments of <paramref name="command"/>. The flag is required, takes a non-blank
    /// value, and may appear once.
    /// </summary>
    public static PromoteAdminArguments Parse(
        string command,
        IReadOnlyList<string> arguments,
        out string[] hostArguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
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
                throw new UsageException($"{EmailFlag} may appear once.");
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
                throw new UsageException($"{EmailFlag} requires an address.");
            }

            email = value;
        }

        hostArguments = [.. remaining];
        return email is null
            ? throw new UsageException($"{command} requires {EmailFlag} <address>.")
            : new PromoteAdminArguments(email);
    }

    /// <summary>The address is never printed, even when the record is.</summary>
    public override string ToString()
    {
        return nameof(PromoteAdminArguments);
    }
}

/// <summary>
/// The <c>grant-analytics</c> mode's work, run after the database guard has opened the write
/// gate: the exit code for the user <paramref name="email"/> names (<c>0</c> granted or already
/// premium, <c>2</c> no such user). Analytics registers it, so the composition root runs the
/// mode without reaching a feature's internals.
/// </summary>
public delegate Task<int> GrantAnalyticsModeCommand(string email, CancellationToken cancellationToken);
