namespace Grimoire.Server.Http;

/// <summary>
/// Serves the committed public OpenAPI document at <c>GET /api/openapi</c> (design
/// Decision 7). The bytes are the checked-in <c>openapi/grimoire-public.json</c>, embedded
/// at compile time, so the served contract is exactly the reviewed one; there is no
/// runtime document generation. The route is anonymous and in neither document.
/// </summary>
internal static class PublicOpenApiDocumentEndpoint
{
    public const string Path = "/api/openapi";
    public const string ResourceName = "Grimoire.Server.openapi.grimoire-public.json";

    private static readonly Lazy<byte[]> Document = new(LoadDocument);

    public static IEndpointRouteBuilder MapPublicOpenApiDocument(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints
            .MapGet(Path, static (HttpContext context) =>
            {
                context.Response.Headers.CacheControl = "no-cache";
                return Results.Bytes(Document.Value, "application/json");
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

        return endpoints;
    }

    /// <summary>The embedded committed public document.</summary>
    internal static byte[] LoadDocument()
    {
        using var stream = typeof(PublicOpenApiDocumentEndpoint).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded public OpenAPI document {ResourceName} is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
