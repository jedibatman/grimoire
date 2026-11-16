using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Catalog.Internal.Bootstrap;

/// <summary>
/// Development bootstrap catalog list and detail endpoints. They live under
/// <c>/app-api/bootstrap</c>, require a signed-in user through the
/// <see cref="AccountsPolicies.AuthenticatedUser"/> policy, and never claim
/// <c>/api/v1</c> ownership.
/// </summary>
internal static class CatalogBootstrapEndpoints
{
    public const string RoutePrefix = "/app-api/bootstrap/catalog";

    private const string ProblemContentType = "application/problem+json";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(RoutePrefix)
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .WithBootstrapOperation();

        group
            .MapGet("/cards", ListCardsAsync)
            .WithName("ListBootstrapCatalogCards")
            .WithSummary("List catalog cards (bootstrap)")
            .Produces<CatalogCardPage>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .Produces<CatalogUnavailableProblemDetails>(
                StatusCodes.Status503ServiceUnavailable,
                ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(
                StatusCodes.Status503ServiceUnavailable,
                CatalogProblems.UnavailableType,
                ProblemTypes.IdentityUnavailable)
            .AddOpenApiOperationTransformer(static (operation, _, _) =>
            {
                DescribeListParameters(operation);
                return Task.CompletedTask;
            });

        group
            .MapGet("/cards/{id:guid}", GetCardAsync)
            .WithName("GetBootstrapCatalogCard")
            .WithSummary("Get a catalog card (bootstrap)")
            .Produces<CatalogCardDetail>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .Produces<CatalogUnavailableProblemDetails>(
                StatusCodes.Status503ServiceUnavailable,
                ProblemContentType)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status404NotFound, CatalogProblems.CardNotFoundType)
            .WithProblemTypes(
                StatusCodes.Status503ServiceUnavailable,
                CatalogProblems.UnavailableType,
                ProblemTypes.IdentityUnavailable);
    }

    // q and page are read from the raw query collection, not bound parameters, so
    // repeated values are rejected rather than comma-joined; DescribeListParameters
    // documents both parameters.
    private static async Task<IResult> ListCardsAsync(
        HttpContext context,
        ICatalogReader reader,
        CancellationToken cancellationToken)
    {
        if (!CatalogListRequest.TryCreate(context.Request.Query, out var request, out var errors))
        {
            return CatalogProblems.Validation(errors);
        }

        try
        {
            var result = await reader.ListAsync(request.Query, request.Page, cancellationToken);
            RecordCatalogState(context, CatalogState.Available);

            return TypedResults.Ok(CatalogTransportMapping.ToTransport(result, request.Query));
        }
        catch (CatalogUnavailableException exception)
        {
            return Unavailable(context, exception);
        }
    }

    private static async Task<IResult> GetCardAsync(
        HttpContext context,
        ICatalogReader reader,
        Guid id,
        CancellationToken cancellationToken)
    {
        try
        {
            var card = await reader.GetDetailAsync(id, cancellationToken);
            RecordCatalogState(context, CatalogState.Available);

            return card is null
                ? CatalogProblems.CardNotFound()
                : TypedResults.Ok(CatalogTransportMapping.ToTransport(card));
        }
        catch (CatalogUnavailableException exception)
        {
            return Unavailable(context, exception);
        }
    }

    private static IResult Unavailable(HttpContext context, CatalogUnavailableException exception)
    {
        var catalogState = RecordCatalogState(context, exception.State.State);

        return CatalogProblems.Unavailable(catalogState);
    }

    private static string RecordCatalogState(HttpContext context, CatalogState state)
    {
        var token = CatalogStateTokens.ToToken(state);
        TargetDiagnosticContext.SetCatalogState(context, token);

        return token;
    }

    private static void DescribeListParameters(OpenApiOperation operation)
    {
        operation.Parameters =
        [
            new OpenApiParameter
            {
                Name = CatalogListRequest.QueryKey,
                In = ParameterLocation.Query,
                Description = "Optional search text, trimmed; blank means no search.",
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    MaxLength = CatalogListRequest.MaximumQueryLength
                }
            },
            new OpenApiParameter
            {
                Name = CatalogListRequest.PageKey,
                In = ParameterLocation.Query,
                Description = "One-based page number. Defaults to 1.",
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.Integer,
                    Format = "int32",
                    Minimum = "1",
                    Maximum = CatalogListRequest.MaximumPage.ToString(
                        System.Globalization.CultureInfo.InvariantCulture),
                    Default = System.Text.Json.Nodes.JsonValue.Create(1)
                }
            }
        ];
    }
}
