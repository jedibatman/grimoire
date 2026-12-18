using System.Text.Json.Nodes;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Collection.Internal.Http;

/// <summary>
/// The export routes for every registered export format (design, Routes, and Decisions 11,
/// 14, and 16):
/// <list type="bullet">
/// <item><c>GET /api/v1/collection/export/{format}</c> for bearer clients, through the
/// <c>ApiScope:cards:read</c> policy and the public <c>errors</c> envelope, in the public
/// document.</item>
/// <item><c>GET /app-api/collection/export/{format}</c> and its <c>/summary</c> for the
/// browser, through the <see cref="AccountsPolicies.AuthenticatedUser"/> session policy and
/// Problem Details, in the application document; safe methods, so no request protection.</item>
/// </list>
/// The format is matched during routing, before any authorization, so an unregistered id is
/// an unknown path that the <c>/api/v1/{**path}</c> or <c>/app-api/{**path}</c> fallback
/// answers; a registered id's parameter segment outranks that catch-all. Then come the scope
/// or session (by policy), the collection gate, and the pipeline, which sends the headers only
/// after every check passed. Query parameters are ignored. Both export routes call one
/// pipeline and send the same bytes for the same collection.
/// </summary>
internal static class CollectionExportEndpoints
{
    public const string PublicPrefix = "/api/v1/collection/export";
    public const string BrowserPrefix = "/app-api/collection/export";

    /// <summary>
    /// The header a browser change answer carries when an export of the owner's collection was
    /// running as the answer was built (design, Global Constraints, Export In Progress Notice).
    /// </summary>
    public const string ExportRunningHeader = "X-Grimoire-Collection-Export-Running";

    private const string ExportRunningValue = "true";

    private const string ExportRunningDescription =
        "Present, with the value true, when an export of the signed-in user's collection was running when this change was saved. " +
        "The change is not in that export.";

    private const string FormatParameter = "format";
    private const string ProblemContentType = "application/problem+json";
    private const string NoStore = "no-store";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Building the registry here fails startup when two providers share an id.
        var registry = endpoints.ServiceProvider.GetRequiredService<CollectionFormatRegistry>();
        var formats = registry.ExportProviders;
        var formatRoute = $"/{{{FormatParameter}:{CollectionExportFormatRouteConstraint.Name}}}";

        endpoints
            .MapGroup(PublicPrefix)
            .WithGroupName(OpenApiDocuments.PublicDocumentName)
            .WithTags(OpenApiDocuments.CollectionTag)
            .MapGet(formatRoute, (HttpContext context, string format, CancellationToken cancellationToken) =>
                ExportAsync(context, format, CollectionTransport.Public, cancellationToken))
            .RequireAuthorization(AccountsPolicies.ForApiScope(ApiScopes.CardsRead))
            .WithSummary("Export the collection as one file of a registered format")
            .WithPublicOperationId("exportCollection")
            .DescribesExport(formats)
            .ProducesPublicFailures(StatusCodes.Status404NotFound, StatusCodes.Status503ServiceUnavailable);

        var browser = endpoints
            .MapGroup(BrowserPrefix)
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .WithTags(OpenApiDocuments.CollectionTag);

        browser
            .MapGet(formatRoute, (HttpContext context, string format, CancellationToken cancellationToken) =>
                ExportAsync(context, format, CollectionTransport.Browser, cancellationToken))
            .WithName("ExportCollection")
            .WithSummary("Download the signed-in user's collection as one file of a registered format")
            .DescribesExport(formats)
            .ProducesBrowserNotFound()
            .ProducesBrowserFailures();

        browser
            .MapGet($"{formatRoute}/summary", SummarizeAsync)
            .WithName("GetCollectionExportSummary")
            .WithSummary("Count the copies an export of a registered format writes and leaves out")
            .DescribesFormat(formats)
            .Produces<CollectionExportSummaryResponse>(StatusCodes.Status200OK)
            .ProducesBrowserNotFound()
            .ProducesBrowserFailures();
    }

    private static async Task<IResult> ExportAsync(
        HttpContext context,
        string format,
        CollectionTransport transport,
        CancellationToken cancellationToken)
    {
        if (await CollectionEndpoints.GateAsync(context, transport, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        await Pipeline(context).ExportAsync(
            Registry(context).Export(format),
            CollectionEndpoints.OwnerId(context),
            transport.Token,
            new HttpExportResponse(context),
            cancellationToken);

        // The pipeline wrote (or aborted) the response.
        return Results.Empty;
    }

    private static async Task<IResult> SummarizeAsync(HttpContext context, string format, CancellationToken cancellationToken)
    {
        if (await CollectionEndpoints.GateAsync(context, CollectionTransport.Browser, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var provider = Registry(context).Export(format);
        var summary = await Pipeline(context).SummarizeAsync(provider, CollectionEndpoints.OwnerId(context), cancellationToken);
        return TypedResults.Ok(CollectionExportSummaryResponse.From(provider.FormatId, summary));
    }

    /// <summary>
    /// Adds <see cref="ExportRunningHeader"/> to a browser change's success answer when
    /// <paramref name="ownerId"/>'s export is running now, after the change committed. The
    /// caller decides the answer changed at least one copy.
    /// </summary>
    public static void MarkChange(HttpContext context, Guid ownerId)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.RequestServices.GetRequiredService<CollectionExportActivity>().IsRunning(ownerId))
        {
            context.Response.Headers[ExportRunningHeader] = ExportRunningValue;
        }
    }

    /// <summary>Declares <see cref="ExportRunningHeader"/>, not required, on the operation's <paramref name="status"/> response.</summary>
    public static RouteHandlerBuilder DeclaresExportRunningHeader(this RouteHandlerBuilder builder, int status) =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            var key = status.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (operation.Responses?.TryGetValue(key, out var declared) is not true || declared is not OpenApiResponse response)
            {
                throw new InvalidOperationException($"The export-running header is declared for {key}, but the operation declares no {key} response.");
            }

            response.Headers ??= new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal);
            response.Headers[ExportRunningHeader] = new OpenApiHeader
            {
                Description = ExportRunningDescription,
                Required = false,
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Enum = [JsonValue.Create(ExportRunningValue)]
                }
            };
            return Task.CompletedTask;
        });

    private static CollectionFormatRegistry Registry(HttpContext context) =>
        context.RequestServices.GetRequiredService<CollectionFormatRegistry>();

    private static ICollectionExportPipeline Pipeline(HttpContext context) =>
        context.RequestServices.GetRequiredService<ICollectionExportPipeline>();

    /// <summary>
    /// The <c>/app-api/{**path}</c> fallback's <c>404</c>, which answers an unregistered format.
    /// </summary>
    internal static RouteHandlerBuilder ProducesBrowserNotFound(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status404NotFound, CollectionProblemTypes.FallbackNotFound);

    /// <summary>
    /// The <c>format</c> path parameter and the <c>200</c> file: one media type per registered
    /// export format, each sent as an attachment.
    /// </summary>
    private static RouteHandlerBuilder DescribesExport(this RouteHandlerBuilder builder, IReadOnlyList<ICollectionExportProvider> formats) =>
        builder
            .Produces(StatusCodes.Status200OK)
            .DescribesFormat(formats)
            .AddOpenApiOperationTransformer((operation, _, _) =>
            {
                if (operation.Responses?.TryGetValue("200", out var declared) == true && declared is OpenApiResponse ok)
                {
                    ok.Description =
                        "The collection in the format the path names, as an attachment named for the export date. No-store; " +
                        "a failure after the headers aborts the response.";
                    ok.Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal);
                    foreach (var mediaType in formats.Select(static format => format.MediaType).Distinct(StringComparer.Ordinal))
                    {
                        ok.Content[mediaType] = new OpenApiMediaType
                        {
                            Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" }
                        };
                    }
                }

                return Task.CompletedTask;
            });

    /// <summary>Documents the <c>format</c> path parameter as a string enum of the registered export ids.</summary>
    private static RouteHandlerBuilder DescribesFormat(this RouteHandlerBuilder builder, IReadOnlyList<ICollectionExportProvider> formats)
    {
        string[] formatIds = [.. formats.Select(static format => format.FormatId)];
        return builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
            {
                if (parameter is { Name: FormatParameter, In: ParameterLocation.Path })
                {
                    parameter.Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        Enum = [.. formatIds.Select(static id => (JsonNode)JsonValue.Create(id))]
                    };
                }
            }

            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// The HTTP response an export writes: status <c>200</c>, the format's media type, an
    /// attachment, <c>no-store</c>, and no buffering, so each flush reaches the client.
    /// </summary>
    private sealed class HttpExportResponse(HttpContext context) : ICollectionExportResponse
    {
        public Stream Body => context.Response.Body;

        public Task StartAsync(string mediaType, string fileName, CancellationToken cancellationToken)
        {
            var response = context.Response;
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = mediaType;
            response.Headers[HeaderNames.ContentDisposition] = $"attachment; filename=\"{fileName}\"";
            response.Headers[HeaderNames.CacheControl] = NoStore;
            context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            return response.StartAsync(cancellationToken);
        }

        public void Abort() => context.Abort();
    }
}
