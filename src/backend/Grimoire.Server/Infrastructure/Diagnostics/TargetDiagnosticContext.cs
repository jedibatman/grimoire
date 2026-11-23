namespace Grimoire.Server.Infrastructure.Diagnostics;

internal static class TargetDiagnosticContext
{
    private static readonly object CatalogStateKey = new();
    private static readonly object CollectionStateKey = new();

    public static void SetCatalogState(HttpContext context, string catalogState)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogState);

        context.Items[CatalogStateKey] = catalogState;
    }

    public static string? GetCatalogState(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Items.TryGetValue(CatalogStateKey, out var value)
            ? value as string
            : null;
    }

    /// <summary>
    /// Records the collection state a collection route consulted, so the request completion
    /// event carries it (migrate-collection design Decision 12).
    /// </summary>
    public static void SetCollectionState(HttpContext context, string collectionState)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(collectionState);

        context.Items[CollectionStateKey] = collectionState;
    }

    public static string? GetCollectionState(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Items.TryGetValue(CollectionStateKey, out var value)
            ? value as string
            : null;
    }
}
