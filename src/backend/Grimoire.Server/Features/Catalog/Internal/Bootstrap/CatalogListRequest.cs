using System.Globalization;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.Extensions.Primitives;

namespace Grimoire.Server.Features.Catalog.Internal.Bootstrap;

/// <summary>
/// The validated, bounded form of the list query string.
/// </summary>
internal sealed record CatalogListRequest(string? Query, int Page)
{
    public const int MaximumQueryLength = CatalogReader.MaximumSearchLength;

    // Keeps the reader's (page - 1) * PageSize offset inside a 32-bit integer.
    public const int MaximumPage = int.MaxValue / CatalogReader.PageSize;

    public const string PageKey = "page";
    public const string QueryKey = "q";

    private static readonly string[] InvalidPage =
        [$"Page must be a single whole number from 1 to {MaximumPage}."];

    private static readonly string[] InvalidQuery =
        [$"Search text must be a single value of at most {MaximumQueryLength} characters after trimming, without control characters."];

    public static bool TryCreate(
        IQueryCollection queryString,
        out CatalogListRequest request,
        out Dictionary<string, string[]> errors)
    {
        ArgumentNullException.ThrowIfNull(queryString);

        return TryCreate(
            queryString[QueryKey],
            queryString[PageKey],
            out request,
            out errors);
    }

    public static bool TryCreate(
        StringValues query,
        StringValues page,
        out CatalogListRequest request,
        out Dictionary<string, string[]> errors)
    {
        errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var pageNumber = 1;
        if (page.Count > 1 ||
            (page.Count == 1 &&
             (!int.TryParse(page[0], NumberStyles.None, CultureInfo.InvariantCulture, out pageNumber) ||
              pageNumber is < 1 or > MaximumPage)))
        {
            errors[PageKey] = InvalidPage;
        }

        string? searchText = null;
        if (query.Count > 1)
        {
            errors[QueryKey] = InvalidQuery;
        }
        else if (query.Count == 1)
        {
            searchText = query[0]?.Trim();
            if (string.IsNullOrEmpty(searchText))
            {
                searchText = null;
            }
            else if (searchText.Length > MaximumQueryLength || searchText.Any(char.IsControl))
            {
                // PostgreSQL text cannot hold NUL, and no catalog name contains a
                // control character, so reject them before the query is built.
                errors[QueryKey] = InvalidQuery;
            }
        }

        request = new CatalogListRequest(errors.Count == 0 ? searchText : null, pageNumber);
        return errors.Count == 0;
    }
}
