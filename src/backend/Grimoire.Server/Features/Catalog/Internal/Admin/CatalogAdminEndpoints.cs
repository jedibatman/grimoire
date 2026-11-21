using System.Globalization;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Catalog.Internal.Admin;

/// <summary>Problem Details types of the browser administrator routes.</summary>
internal static class CatalogAdminProblemTypes
{
    public const string CatalogNotReady = "urn:grimoire:problem:catalog-not-ready";
    public const string JobIneligible = "urn:grimoire:problem:job-ineligible";
    public const string JobNotFound = "urn:grimoire:problem:job-not-found";

    /// <summary>The <c>job-ineligible</c> member holding the job's current summary.</summary>
    public const string JobMember = "job";
}

/// <summary>
/// The two administrator transports over <see cref="CatalogAdminOperations"/> (design
/// Decision 11):
/// <list type="bullet">
/// <item><c>POST /api/v1/admin/catalog/mtg/import</c> for bearer clients, through the
/// <c>ApiScope:catalog:admin</c> policy and then <see cref="AccountsPolicies.InternalAdministrator"/>
/// (Accounts answers the scope <c>403</c> before the administrator one), with the public
/// <c>errors</c> envelope, in the public OpenAPI document. The route is literal, so it outranks
/// the anonymous <c>/api/v1/{**path}</c> fallback.</item>
/// <item><c>/app-api/admin/**</c> for the browser, through the session scheme and
/// <see cref="AccountsPolicies.InternalAdministrator"/>, with the expected-user and antiforgery
/// filters on unsafe methods and Problem Details, in the application document.</item>
/// </list>
/// Administrator status is read from the user row on every request, so a demoted
/// administrator is refused before any handler runs. Bodies bind loosely from a raw JSON object
/// of at most <see cref="MaxBodyBytes"/>; nothing logs a body or a server-local path.
/// </summary>
internal static class CatalogAdminEndpoints
{
    public const string PublicImportPath = "/api/v1/admin/catalog/mtg/import";
    public const string BrowserPrefix = "/app-api/admin";
    public const string AdminTag = TargetOpenApi.AdminTag;

    /// <summary>The largest accepted import body: 16 KiB, as the account routes.</summary>
    public const int MaxBodyBytes = 16 * 1024;

    // Phoenix's status messages, as its ErrorJSON renders them.
    public const string MalformedBodyDetail = "Bad Request";
    public const string UnsupportedMediaTypeDetail = "Unsupported Media Type";
    public const string BodyTooLargeDetail = "Request Entity Too Large";

    private const string JsonContentType = "application/json";
    private const string ProblemContentType = "application/problem+json";
    private const string IdRouteValue = "id";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        MapPublic(endpoints);
        MapBrowser(endpoints);
    }

    private static void MapPublic(IEndpointRouteBuilder endpoints)
    {
        endpoints
            .MapPost(PublicImportPath, ImportPublicAsync)
            .RequireAuthorization(AccountsPolicies.ForApiScope(ApiScopes.CatalogAdmin), AccountsPolicies.InternalAdministrator)
            .WithGroupName(TargetOpenApi.PublicDocumentName)
            .WithTags(AdminTag)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes))
            .WithSummary("Run a privileged MTG catalog import")
            .AddOpenApiOperationTransformer(static (operation, _, _) =>
            {
                // Phoenix's operation identifier. WithName would also set an endpoint name,
                // which must be unique across both transports.
                operation.OperationId = "adminImportCatalog";
                return Task.CompletedTask;
            })
            .DescribesJsonBody<CatalogImportRequest, CatalogImportSource>()
            .Produces<CatalogRefreshJobResponse>(StatusCodes.Status202Accepted, JsonContentType)
            .Produces<PublicApiErrorResponse>(StatusCodes.Status400BadRequest, JsonContentType)
            .Produces<PublicApiErrorResponse>(StatusCodes.Status401Unauthorized, JsonContentType)
            .Produces<PublicApiErrorResponse>(StatusCodes.Status403Forbidden, JsonContentType)
            .Produces<PublicApiErrorResponse>(StatusCodes.Status413PayloadTooLarge, JsonContentType)
            .Produces<PublicApiErrorResponse>(StatusCodes.Status415UnsupportedMediaType, JsonContentType)
            .Produces<PublicApiValidationErrorResponse>(StatusCodes.Status422UnprocessableEntity, JsonContentType);
    }

    private static void MapBrowser(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup(BrowserPrefix)
            .RequireAuthorization(AccountsPolicies.InternalAdministrator)
            .RequireAppApiRequestProtection()
            .WithTags(AdminTag);

        group
            .MapPost("/operations/console", LoadConsoleAsync)
            .WithName("LoadAdminConsole")
            .WithSummary("Run the stale scan and load the operator console")
            .Produces<AdminConsole>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .WithPrincipalChanged();

        group
            .MapGet("/operations/jobs/{id}", GetJobAsync)
            .WithName("GetAdminJob")
            .WithSummary("Read a catalog or pricing refresh job and its audit outcome")
            .Produces<AdminCatalogJobSummary>(StatusCodes.Status200OK)
            .ProducesBrowserFailures()
            .WithJobNotFound();

        group
            .MapPost("/catalog/mtg/import", ImportBrowserAsync)
            .WithName("ImportAdminCatalog")
            .WithSummary("Queue a seed, snapshot, or server-local catalog import")
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes))
            .DescribesJsonBody<AdminCatalogImportRequest, AdminCatalogImportSource>()
            .Produces<AdminCatalogJobSummary>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesBrowserFailures()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge)
            .WithPrincipalChanged();

        group
            .MapPost("/catalog/mtg/pricing-refresh", RefreshPricingAsync)
            .WithName("RefreshAdminPricing")
            .WithSummary("Queue a pricing refresh once the catalog is ready")
            .Produces<AdminCatalogJobSummary>(StatusCodes.Status202Accepted)
            .ProducesUnsafeFailures()
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status409Conflict, CatalogAdminProblemTypes.CatalogNotReady, ProblemTypes.PrincipalChanged);

        group
            .MapPost("/operations/jobs/{id}/retry", static (HttpContext context, string id, CatalogAdminOperations operations, CancellationToken cancellationToken) =>
                ActAsync(context, id, operations.RetryAsync, "The job cannot be retried in its current state.", cancellationToken))
            .WithName("RetryAdminJob")
            .WithSummary("Retry a retryable or discarded catalog or pricing refresh job")
            .Produces<AdminCatalogJobSummary>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .WithJobNotFound()
            .WithJobIneligible();

        group
            .MapPost("/operations/jobs/{id}/cancel", static (HttpContext context, string id, CatalogAdminOperations operations, CancellationToken cancellationToken) =>
                ActAsync(context, id, operations.CancelAsync, "The job cannot be cancelled in its current state.", cancellationToken))
            .WithName("CancelAdminJob")
            .WithSummary("Cancel a queued or scheduled catalog or pricing refresh job")
            .Produces<AdminCatalogJobSummary>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .WithJobNotFound()
            .WithJobIneligible();
    }

    private static async Task<IResult> ImportPublicAsync(
        HttpContext context,
        CatalogAdminOperations operations,
        ILogger<CatalogAdminOperations> logger,
        CancellationToken cancellationToken)
    {
        const string transport = TargetDiagnosticEvents.CatalogAdminPublicTransport;

        // A request with no Content-Type is read as JSON; any other media type is refused,
        // where Phoenix also parsed form bodies (design Decision 10).
        if (!string.IsNullOrEmpty(context.Request.ContentType) && !context.Request.HasJsonContentType())
        {
            TargetDiagnosticEvents.CatalogAdminImportBodyRefused(logger, transport, "unsupported_media_type");
            return PublicError(StatusCodes.Status415UnsupportedMediaType, UnsupportedMediaTypeDetail);
        }

        var body = await ReadBodyAsync(context, cancellationToken);
        if (body.TooLarge)
        {
            TargetDiagnosticEvents.CatalogAdminImportBodyRefused(logger, transport, "too_large");
            return PublicError(StatusCodes.Status413PayloadTooLarge, BodyTooLargeDetail);
        }

        if (body.Malformed)
        {
            TargetDiagnosticEvents.CatalogAdminImportBodyRefused(logger, transport, "malformed");
            return PublicError(StatusCodes.Status400BadRequest, MalformedBodyDetail);
        }

        var outcome = await operations.EnqueueImportAsync(
            CatalogImportInput.FromJson(body.Root, "source", "from_file", "sets_from_file"),
            transport,
            cancellationToken);
        return outcome.Job is { } job
            ? TypedResults.Json(
                new CatalogRefreshJobResponse(CatalogRefreshJobSummary.From(job)),
                statusCode: StatusCodes.Status202Accepted)
            : TypedResults.Json(
                new PublicApiValidationErrorResponse(outcome.Errors),
                statusCode: StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> LoadConsoleAsync(CatalogAdminOperations operations, CancellationToken cancellationToken)
    {
        return TypedResults.Ok(AdminConsole.From(await operations.LoadConsoleAsync(cancellationToken)));
    }

    private static async Task<IResult> GetJobAsync(string id, CatalogAdminOperations operations, CancellationToken cancellationToken)
    {
        return ParseJobId(id) is { } jobId && await operations.GetJobAsync(jobId, cancellationToken) is { } job
            ? TypedResults.Ok(AdminCatalogJobSummary.From(job))
            : JobNotFound();
    }

    private static async Task<IResult> ImportBrowserAsync(
        HttpContext context,
        CatalogAdminOperations operations,
        ILogger<CatalogAdminOperations> logger,
        CancellationToken cancellationToken)
    {
        const string transport = TargetDiagnosticEvents.CatalogAdminBrowserTransport;

        // The account routes' convention: a missing, malformed, or non-JSON body binds as an
        // empty request, so it fails validation under sourceKind.
        var body = context.Request.HasJsonContentType()
            ? await ReadBodyAsync(context, cancellationToken)
            : default;
        if (body.TooLarge)
        {
            TargetDiagnosticEvents.CatalogAdminImportBodyRefused(logger, transport, "too_large");
            return TargetProblemResults.Problem(
                StatusCodes.Status413PayloadTooLarge,
                "The request body is too large.",
                ProblemTypes.PayloadTooLarge,
                ProblemDetailsInstances.TargetApi);
        }

        var outcome = await operations.EnqueueImportAsync(
            CatalogImportInput.FromJson(body.Root, "source", "fromFile", "setsFromFile"),
            transport,
            cancellationToken);
        if (outcome.Job is { } job)
        {
            return TypedResults.Json(AdminCatalogJobSummary.From(job), statusCode: StatusCodes.Status202Accepted);
        }

        return TargetProblemResults.ValidationProblem(
            outcome.Errors.ToDictionary(
                static entry => BrowserField(entry.Key),
                static entry => entry.Value.ToArray(),
                StringComparer.Ordinal),
            "The import request is invalid.",
            ProblemTypes.Validation,
            ProblemDetailsInstances.TargetApi);
    }

    private static async Task<IResult> RefreshPricingAsync(CatalogAdminOperations operations, CancellationToken cancellationToken)
    {
        return await operations.EnqueuePricingAsync(TargetDiagnosticEvents.CatalogAdminBrowserTransport, cancellationToken) is { } job
            ? TypedResults.Json(AdminCatalogJobSummary.From(job), statusCode: StatusCodes.Status202Accepted)
            : TargetProblemResults.Problem(
                StatusCodes.Status409Conflict,
                "Complete a catalog refresh before queuing pricing-only work.",
                CatalogAdminProblemTypes.CatalogNotReady,
                ProblemDetailsInstances.TargetApi);
    }

    private static async Task<IResult> ActAsync(
        HttpContext context,
        string id,
        Func<long, string, CancellationToken, Task<CatalogJobActionOutcome>> act,
        string ineligibleTitle,
        CancellationToken cancellationToken)
    {
        if (ParseJobId(id) is not { } jobId)
        {
            return JobNotFound();
        }

        var actor = context.RequestServices.GetRequiredService<ICurrentUserAccessor>().GetRequired().UserId.ToString("D");
        var outcome = await act(jobId, actor, cancellationToken);
        return outcome switch
        {
            { Outcome: JobRecoveryOutcome.Succeeded, Job: { } job } => TypedResults.Ok(AdminCatalogJobSummary.From(job)),
            { Outcome: JobRecoveryOutcome.Ineligible, Job: { } job } => TargetProblemResults.Problem(
                StatusCodes.Status409Conflict,
                ineligibleTitle,
                CatalogAdminProblemTypes.JobIneligible,
                ProblemDetailsInstances.TargetApi,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [CatalogAdminProblemTypes.JobMember] = AdminCatalogJobSummary.From(job)
                }),
            _ => JobNotFound()
        };
    }

    /// <summary>A job identity: digits only, from 1. Anything else names no job.</summary>
    private static long? ParseJobId(string id)
    {
        return long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var jobId) && jobId > 0 ? jobId : null;
    }

    private static IResult JobNotFound()
    {
        return TargetProblemResults.Problem(
            StatusCodes.Status404NotFound,
            "The job was not found.",
            CatalogAdminProblemTypes.JobNotFound,
            ProblemDetailsInstances.TargetApi);
    }

    private static Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<PublicApiErrorResponse> PublicError(int status, string detail)
    {
        return TypedResults.Json(new PublicApiErrorResponse(new PublicApiError(detail)), statusCode: status);
    }

    private static string BrowserField(string field) => field switch
    {
        CatalogImportRequestNormalizer.SourceKindField => "sourceKind",
        CatalogImportRequestNormalizer.FromFileField => "fromFile",
        CatalogImportRequestNormalizer.SetsFromFileField => "setsFromFile",
        _ => field
    };

    /// <summary>
    /// Reads at most <see cref="MaxBodyBytes"/>, refusing a larger body by its declared length
    /// or by what is read. An empty body has no root; any other body must parse as JSON.
    /// </summary>
    private static async Task<RequestBody> ReadBodyAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength > MaxBodyBytes)
        {
            return new RequestBody(null, false, true);
        }

        var buffer = new byte[MaxBodyBytes + 1];
        var length = 0;
        try
        {
            int read;
            while (length < buffer.Length &&
                   (read = await context.Request.Body.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
            {
                length += read;
            }
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return new RequestBody(null, false, true);
        }

        if (length > MaxBodyBytes)
        {
            return new RequestBody(null, false, true);
        }

        if (length == 0)
        {
            return new RequestBody(null, false, false);
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.AsMemory(0, length));
            return new RequestBody(document.RootElement.Clone(), false, false);
        }
        catch (JsonException)
        {
            return new RequestBody(null, true, false);
        }
    }

    private readonly record struct RequestBody(JsonElement? Root, bool Malformed, bool TooLarge);

    /// <summary>The session <c>401</c>, the administrator <c>403</c>, and the identity <c>503</c>.</summary>
    private static RouteHandlerBuilder ProducesBrowserFailures(this RouteHandlerBuilder builder)
    {
        return builder
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .ProducesProblem(StatusCodes.Status403Forbidden, ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status403Forbidden, ProblemTypes.Forbidden)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);
    }

    /// <summary>The browser failures plus the antiforgery <c>400</c> of an unsafe method.</summary>
    private static RouteHandlerBuilder ProducesUnsafeFailures(this RouteHandlerBuilder builder)
    {
        return builder
            .ProducesProblem(StatusCodes.Status400BadRequest, ProblemContentType)
            .ProducesBrowserFailures()
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Antiforgery);
    }

    /// <summary>
    /// Documents a required JSON body of <typeparamref name="TBody"/>, whose <c>source</c>
    /// references the <typeparamref name="TSource"/> component, without
    /// <c>Accepts</c> metadata. That metadata would also make routing match only JSON
    /// requests, so a request without a Content-Type or with a form body would fall through
    /// to the fallback <c>404</c> instead of reaching the handler, which answers it.
    /// </summary>
    private static RouteHandlerBuilder DescribesJsonBody<TBody, TSource>(this RouteHandlerBuilder builder)
        where TSource : struct, Enum
    {
        return builder.AddOpenApiOperationTransformer(static async (operation, context, cancellationToken) =>
        {
            var document = context.Document ?? throw new InvalidOperationException("The operation has no document.");
            var id = typeof(TBody).Name;
            var sourceId = typeof(TSource).Name;
            var schema = await context.GetOrCreateSchemaAsync(typeof(TBody), null, cancellationToken);
            document.AddComponent<IOpenApiSchema>(sourceId, await context.GetOrCreateSchemaAsync(typeof(TSource), null, cancellationToken));
            schema.Properties!["source"] = new OpenApiSchemaReference(sourceId, document);
            document.AddComponent<IOpenApiSchema>(id, schema);
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
                {
                    [JsonContentType] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(id, document) }
                }
            };
        });
    }

    private static RouteHandlerBuilder WithPrincipalChanged(this RouteHandlerBuilder builder)
    {
        return builder
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.PrincipalChanged);
    }

    private static RouteHandlerBuilder WithJobNotFound(this RouteHandlerBuilder builder)
    {
        return builder
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status404NotFound, CatalogAdminProblemTypes.JobNotFound);
    }

    private static RouteHandlerBuilder WithJobIneligible(this RouteHandlerBuilder builder)
    {
        return builder
            .Produces<AdminJobIneligibleProblem>(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status409Conflict, CatalogAdminProblemTypes.JobIneligible, ProblemTypes.PrincipalChanged);
    }
}
