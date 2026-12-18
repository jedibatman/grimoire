namespace Grimoire.Server.Features.Collection.Internal.Portability;

/// <summary>
/// The <c>collectionImportFormat</c> route constraint (design Decision 16): a <c>{format}</c>
/// segment matches only a registered import id, ordinally. It runs during routing, before any
/// authorization, so an unregistered id matches no import route and answers as any unknown path.
/// </summary>
internal sealed class CollectionImportFormatRouteConstraint(CollectionFormatRegistry registry) : IRouteConstraint
{
    public const string Name = "collectionImportFormat";

    public bool Match(
        HttpContext? httpContext,
        IRouter? route,
        string routeKey,
        RouteValueDictionary values,
        RouteDirection routeDirection)
    {
        ArgumentNullException.ThrowIfNull(values);

        return values.TryGetValue(routeKey, out var value) && value is string formatId && registry.TryGetImport(formatId, out _);
    }
}

/// <summary>
/// The <c>collectionExportFormat</c> route constraint (design Decision 16): a <c>{format}</c>
/// segment matches only a registered export id, ordinally. It runs during routing, before any
/// authorization, so an unregistered id matches no export route and answers as any unknown path.
/// </summary>
internal sealed class CollectionExportFormatRouteConstraint(CollectionFormatRegistry registry) : IRouteConstraint
{
    public const string Name = "collectionExportFormat";

    public bool Match(
        HttpContext? httpContext,
        IRouter? route,
        string routeKey,
        RouteValueDictionary values,
        RouteDirection routeDirection)
    {
        ArgumentNullException.ThrowIfNull(values);

        return values.TryGetValue(routeKey, out var value) && value is string formatId && registry.TryGetExport(formatId, out _);
    }
}
