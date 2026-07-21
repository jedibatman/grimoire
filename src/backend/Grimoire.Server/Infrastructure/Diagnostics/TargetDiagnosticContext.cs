namespace Grimoire.Server.Infrastructure.Diagnostics;

internal static class TargetDiagnosticContext
{
    private static readonly object CatalogStateKey = new();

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
}
