using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Catalog.Internal.Http;

/// <summary>
/// The two catalog transports over one read service (design Decision 6):
/// <list type="bullet">
/// <item><c>/api/v1/catalog/mtg/**</c> for bearer clients, through the shared
/// <c>ApiScope:catalog:read</c> policy and the public <c>errors</c> envelope, in the
/// public OpenAPI document. The routes are literal, so they outrank the anonymous
/// <c>/api/v1/{**path}</c> fallback.</item>
/// <item><c>/app-api/catalog/mtg/**</c> for the browser, through the
/// <see cref="AccountsPolicies.AuthenticatedUser"/> session policy and Problem Details, in
/// the application document.</item>
/// </list>
/// Every operation checks scope (by policy), then readiness, then the search-text bound or
/// the identifier. Identifiers are bound as strings, so a malformed one is answered here
/// and never falls through to a fallback. The request completion event carries the
/// catalog state; nothing logs the search text, a filter, an identifier, or a payload.
/// </summary>
internal static class CatalogEndpoints
{
    public const string PublicPrefix = "/api/v1/catalog/mtg";
    public const string BrowserPrefix = "/app-api/catalog/mtg";
    public const string CatalogTag = "Catalog";
    public const string IdentifierRouteValue = "id";

    private const string JsonContentType = "application/json";
    private const string ProblemContentType = "application/problem+json";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        MapPublic(endpoints);
        MapBrowser(endpoints);
    }

    private static void MapPublic(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup(PublicPrefix)
            .RequireAuthorization(AccountsPolicies.ForApiScope(ApiScopes.CatalogRead))
            .WithGroupName(TargetOpenApi.PublicDocumentName)
            .WithTags(CatalogTag);

        group
            .MapGet("/cards", static (HttpContext context, CancellationToken cancellationToken) =>
                SearchAsync(context, CatalogTransport.Public, cancellationToken))
            .WithSummary("Search MTG Oracle cards")
            .WithPublicOperationId("searchCatalogCards")
            .Produces<CatalogSearchResponse>(StatusCodes.Status200OK)
            .ProducesPublicFailures(StatusCodes.Status400BadRequest, StatusCodes.Status503ServiceUnavailable)
            .AddOpenApiOperationTransformer(static (operation, _, _) =>
            {
                DescribeSearchParameters(operation);
                return Task.CompletedTask;
            });

        group
            .MapGet("/cards/{id}", static (HttpContext context, string id, CancellationToken cancellationToken) =>
                GetCardAsync(context, CatalogTransport.Public, id, cancellationToken))
            .WithSummary("Fetch a single MTG Oracle card")
            .WithPublicOperationId("getCatalogCard")
            .Produces<CatalogOracleCardDetailResponse>(StatusCodes.Status200OK)
            .ProducesPublicFailures(
                StatusCodes.Status400BadRequest,
                StatusCodes.Status404NotFound,
                StatusCodes.Status503ServiceUnavailable)
            .DescribesIdentifier("Scryfall Oracle card UUID");

        group
            .MapGet("/cards/{id}/prints", static (HttpContext context, string id, CancellationToken cancellationToken) =>
                GetGroupedPrintsAsync(context, CatalogTransport.Public, id, cancellationToken))
            .WithSummary("List printings for a single MTG Oracle card")
            .WithPublicOperationId("listCatalogCardPrints")
            .Produces<CatalogGroupedPrintsResponse>(StatusCodes.Status200OK)
            .ProducesPublicFailures(
                StatusCodes.Status400BadRequest,
                StatusCodes.Status404NotFound,
                StatusCodes.Status503ServiceUnavailable)
            .DescribesIdentifier("Scryfall Oracle card UUID");

        group
            .MapGet("/prints/{id}", static (HttpContext context, string id, CancellationToken cancellationToken) =>
                GetPrintAsync(context, CatalogTransport.Public, id, cancellationToken))
            .WithSummary("Fetch a single MTG print")
            .WithPublicOperationId("getCatalogPrint")
            .Produces<CatalogIndividualPrintResponse>(StatusCodes.Status200OK)
            .ProducesPublicFailures(
                StatusCodes.Status400BadRequest,
                StatusCodes.Status404NotFound,
                StatusCodes.Status503ServiceUnavailable)
            .DescribesIdentifier("Scryfall print UUID");
    }

    private static void MapBrowser(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup(BrowserPrefix)
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .WithTags(CatalogTag);

        group
            .MapGet("/cards", static (HttpContext context, CancellationToken cancellationToken) =>
                SearchAsync(context, CatalogTransport.Browser, cancellationToken))
            .WithName("SearchCatalogCards")
            .WithSummary("Search MTG Oracle cards")
            .Produces<CatalogSearchResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesBrowserFailures()
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation)
            .AddOpenApiOperationTransformer(static (operation, _, _) =>
            {
                DescribeSearchParameters(operation);
                return Task.CompletedTask;
            });

        group
            .MapGet("/cards/{id}", static (HttpContext context, string id, CancellationToken cancellationToken) =>
                GetCardAsync(context, CatalogTransport.Browser, id, cancellationToken))
            .WithName("GetCatalogCard")
            .WithSummary("Fetch a single MTG Oracle card")
            .Produces<CatalogOracleCardDetailResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .ProducesBrowserFailures()
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation)
            .WithProblemTypes(StatusCodes.Status404NotFound, CatalogProblemTypes.CardNotFound)
            .DescribesIdentifier("Scryfall Oracle card UUID");

        group
            .MapGet("/cards/{id}/prints", static (HttpContext context, string id, CancellationToken cancellationToken) =>
                GetGroupedPrintsAsync(context, CatalogTransport.Browser, id, cancellationToken))
            .WithName("ListCatalogCardPrints")
            .WithSummary("List printings for a single MTG Oracle card")
            .Produces<CatalogGroupedPrintsResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .ProducesBrowserFailures()
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation)
            .WithProblemTypes(StatusCodes.Status404NotFound, CatalogProblemTypes.CardNotFound)
            .DescribesIdentifier("Scryfall Oracle card UUID");

        group
            .MapGet("/prints/{id}", static (HttpContext context, string id, CancellationToken cancellationToken) =>
                GetPrintAsync(context, CatalogTransport.Browser, id, cancellationToken))
            .WithName("GetCatalogPrint")
            .WithSummary("Fetch a single MTG print")
            .Produces<CatalogIndividualPrintResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .ProducesBrowserFailures()
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation)
            .WithProblemTypes(StatusCodes.Status404NotFound, CatalogProblemTypes.PrintNotFound)
            .DescribesIdentifier("Scryfall print UUID");

        group
            .MapGet("/filter-options", static (HttpContext context, CancellationToken cancellationToken) =>
                GetFilterOptionsAsync(context, cancellationToken))
            .WithName("GetCatalogFilterOptions")
            .WithSummary("List the MTG catalog filter options")
            .Produces<CatalogFilterOptionsResponse>(StatusCodes.Status200OK)
            .ProducesBrowserFailures();
    }

    private static async Task<IResult> SearchAsync(
        HttpContext context,
        CatalogTransport transport,
        CancellationToken cancellationToken)
    {
        var binding = CatalogParameterBinder.BindSearch(context.Request.QueryString);

        return await ReadAsync(context, transport, binding.Request is null ? transport.QueryTooLong() : null, async (reads, locale) =>
            TypedResults.Ok(await reads.SearchAsync(binding.Request!, locale, cancellationToken)), cancellationToken);
    }

    private static Task<IResult> GetCardAsync(
        HttpContext context,
        CatalogTransport transport,
        string id,
        CancellationToken cancellationToken)
    {
        var identifier = CatalogParameterBinder.BindIdentifier(id);

        return ReadAsync(context, transport, identifier is null ? transport.MalformedIdentifier() : null, async (reads, locale) =>
            await reads.GetCardAsync(identifier!.Value, locale, cancellationToken) is { } card
                ? TypedResults.Ok(new CatalogOracleCardDetailResponse(card))
                : transport.CardNotFound(), cancellationToken);
    }

    private static Task<IResult> GetGroupedPrintsAsync(
        HttpContext context,
        CatalogTransport transport,
        string id,
        CancellationToken cancellationToken)
    {
        var identifier = CatalogParameterBinder.BindIdentifier(id);

        return ReadAsync(context, transport, identifier is null ? transport.MalformedIdentifier() : null, async (reads, locale) =>
            await reads.GetGroupedPrintsAsync(identifier!.Value, locale, cancellationToken) is { } prints
                ? TypedResults.Ok(new CatalogGroupedPrintsResponse(prints))
                : transport.CardNotFound(), cancellationToken);
    }

    private static Task<IResult> GetPrintAsync(
        HttpContext context,
        CatalogTransport transport,
        string id,
        CancellationToken cancellationToken)
    {
        var identifier = CatalogParameterBinder.BindIdentifier(id);

        return ReadAsync(context, transport, identifier is null ? transport.MalformedIdentifier() : null, async (reads, locale) =>
            await reads.GetPrintAsync(identifier!.Value, locale, cancellationToken) is { } print
                ? TypedResults.Ok(new CatalogIndividualPrintResponse(print))
                : transport.PrintNotFound(), cancellationToken);
    }

    private static Task<IResult> GetFilterOptionsAsync(HttpContext context, CancellationToken cancellationToken)
    {
        return ReadAsync(context, CatalogTransport.Browser, inputRefusal: null, async (reads, locale) =>
            TypedResults.Ok(new CatalogFilterOptionsResponse(
                await reads.GetFilterOptionsAsync(locale, cancellationToken))), cancellationToken);
    }

    /// <summary>
    /// Readiness, then the bound input, then the read. Scope has already been checked by
    /// the endpoint's policy, so an unauthorized caller never reaches readiness.
    /// </summary>
    /// <param name="inputRefusal">The answer for malformed input; given only after readiness.</param>
    private static async Task<IResult> ReadAsync(
        HttpContext context,
        CatalogTransport transport,
        IResult? inputRefusal,
        Func<ICatalogReadService, string, Task<IResult>> read,
        CancellationToken cancellationToken)
    {
        var services = context.RequestServices;
        var readiness = await services.GetRequiredService<ICatalogReadiness>().GetAsync(cancellationToken);
        if (readiness.State != CatalogState.Available)
        {
            return Unavailable(context, transport, readiness.State, readiness.Reason);
        }

        RecordCatalogState(context, CatalogState.Available);
        if (inputRefusal is not null)
        {
            return inputRefusal;
        }

        var locale = services.GetRequiredService<IDisplayLocaleResolver>().Resolve(
            services.GetRequiredService<ICurrentUserAccessor>().GetRequired().Locale,
            context.Request.Headers.AcceptLanguage is { Count: > 0 } acceptLanguage ? acceptLanguage.ToString() : null);

        try
        {
            return await read(services.GetRequiredService<ICatalogReadService>(), locale);
        }
        catch (CatalogReadUnavailableException unavailable)
        {
            services.GetRequiredService<ICatalogReadinessInvalidation>().Invalidate();
            return Unavailable(context, transport, unavailable.State, unavailable.Reason);
        }
        catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
        {
            // A raw 42501 from a read that did not translate it is still the unavailable
            // answer, never an unexpected error.
            services.GetRequiredService<ICatalogReadinessInvalidation>().Invalidate();
            return Unavailable(
                context,
                transport,
                CatalogState.Incompatible,
                CatalogReadFailures.PrivilegeDeniedReason);
        }
    }

    private static IResult Unavailable(HttpContext context, CatalogTransport transport, CatalogState state, string reason)
    {
        RecordCatalogState(context, state);
        return transport.Unavailable(state, reason);
    }

    private static void RecordCatalogState(HttpContext context, CatalogState state)
    {
        TargetDiagnosticContext.SetCatalogState(context, CatalogStateTokens.ToToken(state));
    }

    private static RouteHandlerBuilder WithPublicOperationId(this RouteHandlerBuilder builder, string operationId)
    {
        // Phoenix's operation identifiers. WithName would also set an endpoint name, which
        // must be unique across both transports.
        return builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            operation.OperationId = operationId;
            return Task.CompletedTask;
        });
    }

    /// <summary>The documented <c>errors</c> envelope for each status, plus the bearer <c>401</c> and <c>403</c>.</summary>
    private static RouteHandlerBuilder ProducesPublicFailures(this RouteHandlerBuilder builder, params int[] statuses)
    {
        foreach (var status in statuses.Append(StatusCodes.Status401Unauthorized).Append(StatusCodes.Status403Forbidden).Order())
        {
            builder.Produces<PublicApiErrorResponse>(status, JsonContentType);
        }

        return builder;
    }

    /// <summary>The session <c>401</c> and the catalog or identity <c>503</c>.</summary>
    private static RouteHandlerBuilder ProducesBrowserFailures(this RouteHandlerBuilder builder)
    {
        return builder
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .Produces<CatalogUnavailableProblem>(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(
                StatusCodes.Status503ServiceUnavailable,
                CatalogProblemTypes.Unavailable,
                ProblemTypes.IdentityUnavailable);
    }

    private static RouteHandlerBuilder DescribesIdentifier(this RouteHandlerBuilder builder, string description)
    {
        return builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            foreach (var parameter in operation.Parameters ?? [])
            {
                if (parameter is OpenApiParameter { Name: IdentifierRouteValue } identifier)
                {
                    identifier.Description =
                        $"{description}, in its 36-character hyphenated form. Any other value is a 400.";
                }
            }

            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// The handlers read the raw query string, so the generator sees no parameter; these
    /// are the documented ones. Multi-value filters use the bracket keys the browser
    /// client sends; plain repeated keys bind the same way.
    /// </summary>
    private static void DescribeSearchParameters(OpenApiOperation operation)
    {
        operation.Parameters =
        [
            new OpenApiParameter
            {
                Name = CatalogParameterBinder.QueryKey,
                In = ParameterLocation.Query,
                Description =
                    "Card name or face name search text, trimmed. Omit, leave blank, or set to * to browse. " +
                    $"More than {CatalogSearchRequest.MaximumQueryCodePoints} characters (Unicode code points) after trimming is a 400.",
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    MaxLength = CatalogSearchRequest.MaximumQueryCodePoints
                }
            },
            new OpenApiParameter
            {
                Name = CatalogParameterBinder.PageKey,
                In = ParameterLocation.Query,
                Description = "One-based page. Any value other than digits from 1 to 2147483647 selects page 1.",
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.Integer,
                    Format = "int32",
                    Minimum = "1",
                    Maximum = int.MaxValue.ToString(CultureInfo.InvariantCulture),
                    Default = JsonValue.Create(1)
                }
            },
            ArrayParameter(
                CatalogParameterBinder.SetsKey,
                "Set codes, matched case-insensitively. Combined with rarities, one print must satisfy both."),
            ArrayParameter(
                CatalogParameterBinder.RaritiesKey,
                "Print rarities, matched case-insensitively. Combined with sets, one print must satisfy both."),
            ArrayParameter(
                CatalogParameterBinder.ColorsKey,
                "Color identity letters W, U, B, R, G, or C. Every selected color must be present; C alone means colorless."),
            ArrayParameter(
                CatalogParameterBinder.TypesKey,
                "Type-line fragments, any of which may match, case-insensitively.")
        ];
    }

    private static OpenApiParameter ArrayParameter(string key, string description)
    {
        return new OpenApiParameter
        {
            Name = key + "[]",
            In = ParameterLocation.Query,
            Description = $"{description} Values are trimmed and blanks dropped.",
            Style = ParameterStyle.Form,
            Explode = true,
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Items = new OpenApiSchema { Type = JsonSchemaType.String }
            }
        };
    }
}

/// <summary>
/// Documents the browser catalog <c>503</c> body in the application document. The
/// runtime body is written by the shared Problem Details service with the same members.
/// The identity-unavailable <c>503</c> carries only the first five, so the catalog members
/// are optional rather than nullable: when present, <c>catalogState</c> is one of the
/// non-null string tokens.
/// </summary>
internal sealed record CatalogUnavailableProblem(
    string Type,
    string Title,
    int Status,
    string Instance,
    string TraceId)
{
    /// <summary>Present only on the catalog <c>503</c>.</summary>
    public CatalogUnavailableStateToken CatalogState { get; init; }

    /// <summary>Present only on the catalog <c>503</c>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CatalogReason { get; init; }
}

/// <summary>The catalog states that refuse reads.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CatalogUnavailableStateToken>))]
internal enum CatalogUnavailableStateToken
{
    [JsonStringEnumMemberName(CatalogStateTokens.Absent)]
    Absent,

    [JsonStringEnumMemberName(CatalogStateTokens.Incompatible)]
    Incompatible,

    [JsonStringEnumMemberName(CatalogStateTokens.NotReady)]
    NotReady
}
