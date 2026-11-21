namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>
/// The <c>catalog-sync</c> arguments: <c>--force</c>, <c>--from-file &lt;path&gt;</c>, and
/// <c>--sets-from-file &lt;path&gt;</c> (each value also as <c>--option=value</c>). A repeated
/// file option keeps its last value, as Phoenix's <c>OptionParser</c> does. The values are
/// validated by the enqueue, not here, and are never echoed in a usage error.
/// </summary>
public sealed record CatalogSyncArguments(bool Force, string? FromFile, string? SetsFromFile)
{
    public const string ForceOption = "--force";
    public const string FromFileOption = "--from-file";
    public const string SetsFromFileOption = "--sets-from-file";

    /// <summary>Parses the mode's own arguments; anything else, or an option without its value, is an error.</summary>
    public static bool TryParse(IReadOnlyList<string> arguments, out CatalogSyncArguments parsed, out string? error)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var force = false;
        string? fromFile = null;
        string? setsFromFile = null;
        parsed = new CatalogSyncArguments(false, null, null);
        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            if (argument == ForceOption)
            {
                force = true;
                continue;
            }

            var separator = argument.IndexOf('=', StringComparison.Ordinal);
            var option = separator < 0 ? argument : argument[..separator];
            if (option is not (FromFileOption or SetsFromFileOption))
            {
                var unrecognized = argument.StartsWith('-') ? $"'{option}' is not recognized" : "positional arguments are not accepted";
                error = $"catalog-sync accepts only {ForceOption}, {FromFileOption} <path>, and {SetsFromFileOption} <path>; {unrecognized}.";
                return false;
            }

            string value;
            if (separator >= 0)
            {
                value = argument[(separator + 1)..];
            }
            else if (index + 1 < arguments.Count && !arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                value = arguments[++index];
            }
            else
            {
                error = $"{option} requires a path.";
                return false;
            }

            if (option == FromFileOption)
            {
                fromFile = value;
            }
            else
            {
                setsFromFile = value;
            }
        }

        parsed = new CatalogSyncArguments(force, fromFile, setsFromFile);
        error = null;
        return true;
    }
}

/// <summary>
/// The <c>catalog-sync</c> one-shot mode's work (design Decision 12), run after the
/// target-database guard has opened the write gate: it validates the arguments with the same
/// rules as the other administrator seams and enqueues one snapshot <c>catalog.refresh</c> job
/// through the web role, then prints its summary. It never runs the import.
/// </summary>
public interface ICatalogSyncCommand
{
    /// <summary>
    /// Enqueues the refresh, or reports the field errors; returns <c>0</c> after an enqueue or
    /// a partition reuse and <c>2</c> on a validation failure.
    /// </summary>
    Task<int> RunAsync(CatalogSyncArguments arguments, TextWriter output, TextWriter errorOutput, CancellationToken cancellationToken);
}
