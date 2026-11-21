namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>The <c>catalog-bootstrap</c> arguments: only <c>--force</c>.</summary>
public sealed record CatalogBootstrapArguments(bool Force)
{
    public const string ForceOption = "--force";

    /// <summary>Parses the mode's own arguments; anything but <c>--force</c> is an error.</summary>
    public static bool TryParse(IReadOnlyList<string> arguments, out CatalogBootstrapArguments parsed, out string? error)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var force = false;
        foreach (var argument in arguments)
        {
            if (argument == ForceOption)
            {
                force = true;
                continue;
            }

            parsed = new CatalogBootstrapArguments(false);
            error = $"catalog-bootstrap accepts only {ForceOption}; '{argument}' is not recognized.";
            return false;
        }

        parsed = new CatalogBootstrapArguments(force);
        error = null;
        return true;
    }
}

/// <summary>
/// The <c>catalog-bootstrap</c> one-shot mode's work, run after the target-database guard has
/// passed and opened the write gate: it imports the committed seed inline as the web role,
/// under the catalog write lock, and writes no job row.
/// </summary>
public interface ICatalogBootstrapCommand
{
    /// <summary>Imports the committed seed inline; returns the process exit code.</summary>
    Task<int> RunAsync(CatalogBootstrapArguments arguments, CancellationToken cancellationToken);
}
