using System.Text.Json.Nodes;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Collection.Internal.Http;

/// <summary>
/// The browser-only import routes, <c>/app-api/collection/import/{format}/preview</c> and
/// <c>/apply</c>, for every registered import format (design Decisions 14 to 16), under the
/// <see cref="AccountsPolicies.AuthenticatedUser"/> session policy, request protection, and
/// Problem Details, in the application document; no bearer transport mirrors them. The format
/// is matched during routing, before any authorization; then come the session (by policy),
/// request protection, the collection gate, the format's body limit, and the request members.
/// The pipeline decides everything else.
/// </summary>
internal static class CollectionImportEndpoints
{
    public const string Prefix = "/app-api/collection/import";

    private const string FormatParameter = "format";
    private const string ProblemContentType = "application/problem+json";
    private const string MultipartContentType = "multipart/form-data";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Building the registry here fails startup when two providers share an id.
        var registry = endpoints.ServiceProvider.GetRequiredService<CollectionFormatRegistry>();
        string[] formatIds = [.. registry.ImportProviders.Select(static provider => provider.FormatId)];
        var modes = string.Join(
            "; ",
            registry.ImportProviders.Select(static provider => $"{string.Join(" or ", provider.Modes)} for {provider.FormatId}"));

        // The route's request size limit is the largest format's; a handler reads at most its
        // own format's limit and answers 413 past it.
        var bodyLimit = registry.LargestImportBodyLimitBytes;
        var group = endpoints
            .MapGroup($"{Prefix}/{{{FormatParameter}:{CollectionImportFormatRouteConstraint.Name}}}")
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireAppApiRequestProtection()
            .WithTags(OpenApiDocuments.CollectionTag);

        group
            .MapPost("/preview", PreviewAsync)
            .WithName("PreviewCollectionImport")
            .WithSummary("Preview one file of a registered format without changing the collection")
            .WithBodyLimit(bodyLimit)
            .DescribesImport(formatIds, modes, apply: false)
            .Produces<CollectionImportPreviewResponse>(StatusCodes.Status200OK)
            .ProducesBrowserNotFound()
            .ProducesUnsafeBrowserFailures()
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.PrincipalChanged);

        group
            .MapPost("/apply", ApplyAsync)
            .WithName("ApplyCollectionImport")
            .WithSummary("Apply a re-uploaded file after rebuilding and verifying its preview")
            .WithBodyLimit(bodyLimit)
            .DescribesImport(formatIds, modes, apply: true)
            .Produces<CollectionImportApplyResponse>(StatusCodes.Status200OK)
            .DeclaresExportRunningHeader(StatusCodes.Status200OK)
            .ProducesBrowserNotFound()
            .ProducesUnsafeBrowserFailures()
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(
                StatusCodes.Status409Conflict,
                CollectionProblemTypes.ImportStale,
                CollectionProblemTypes.Conflict,
                ProblemTypes.PrincipalChanged)
            .Produces<CollectionImportIncompleteProblem>(StatusCodes.Status422UnprocessableEntity, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status422UnprocessableEntity, CollectionProblemTypes.ImportIncomplete);
    }

    private static async Task<IResult> PreviewAsync(string format, HttpContext context, CancellationToken cancellationToken)
    {
        var provider = Registry(context).Import(format);
        var (request, refusal) = await ReadRequestAsync(context, provider, apply: false, cancellationToken);
        if (request is null)
        {
            return refusal!;
        }

        var plan = await Pipeline(context).PreviewAsync(
            provider,
            request.File,
            request.Mode,
            request.NoAccountIds,
            CollectionEndpoints.OwnerId(context),
            cancellationToken);
        return TypedResults.Ok(CollectionImportPreviewResponse.From(provider.FormatId, request.Mode, plan));
    }

    private static async Task<IResult> ApplyAsync(string format, HttpContext context, CancellationToken cancellationToken)
    {
        var transport = CollectionTransport.Browser;
        var provider = Registry(context).Import(format);
        var (request, refusal) = await ReadRequestAsync(context, provider, apply: true, cancellationToken);
        if (request is null)
        {
            return refusal!;
        }

        var outcome = await Pipeline(context).ApplyAsync(
            provider,
            request.File,
            request.Mode,
            request.NoAccountIds,
            request.PreviewFingerprint!,
            CollectionEndpoints.OwnerId(context),
            transport.Token,
            cancellationToken);
        if (outcome is CollectionImportApplyOutcome.Applied { Result.Changed: true })
        {
            CollectionExportEndpoints.MarkChange(context, CollectionEndpoints.OwnerId(context));
        }

        return outcome switch
        {
            CollectionImportApplyOutcome.Applied { Result: var applied } =>
                TypedResults.Ok(CollectionImportApplyResponse.From(provider.FormatId, applied)),
            CollectionImportApplyOutcome.Stale => ProblemResults.Problem(
                StatusCodes.Status409Conflict,
                CollectionFailureText.ImportStaleTitle,
                CollectionProblemTypes.ImportStale,
                ProblemDetailsInstances.AppApi),
            CollectionImportApplyOutcome.Incomplete { Plan: var plan } => ProblemResults.Problem(
                StatusCodes.Status422UnprocessableEntity,
                CollectionFailureText.ImportIncompleteTitle,
                CollectionProblemTypes.ImportIncomplete,
                ProblemDetailsInstances.AppApi,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [CollectionProblemTypes.PreviewMember] = CollectionImportPreviewResponse.From(provider.FormatId, request.Mode, plan)
                }),
            CollectionImportApplyOutcome.Conflict => transport.Conflict(),
            CollectionImportApplyOutcome.Unavailable { State: var state } =>
                CollectionEndpoints.Unavailable(context, transport, state, "collection_unavailable"),
            _ => throw new InvalidOperationException("Unknown collection import apply outcome.")
        };
    }

    /// <summary>
    /// The checks both routes share after routing, authorization, and request protection: the
    /// collection gate, the format's body limit, then the request members. Either the request or
    /// the refusal that answers it.
    /// </summary>
    private static async Task<(CollectionImportRequest? Request, IResult? Refusal)> ReadRequestAsync(
        HttpContext context,
        ICollectionImportProvider provider,
        bool apply,
        CancellationToken cancellationToken)
    {
        if (await CollectionEndpoints.GateAsync(context, CollectionTransport.Browser, cancellationToken) is { } refusal)
        {
            return (null, refusal);
        }

        if (await CollectionImportBodies.ReadAsync(context.Request, provider.BodyLimitBytes, cancellationToken) is not { } body ||
            await CollectionImportBodies.ReadUploadAsync(context.Request, body, provider.BodyLimitBytes, cancellationToken) is not { } upload)
        {
            return (null, PayloadTooLarge());
        }

        // The file's raw bytes go to the provider, which answers encoding and size itself.
        var (request, errors) = CollectionImportBodies.Validate(upload, provider, apply);
        return request is null ? (null, Invalid(errors)) : (request, null);
    }

    /// <summary>The <c>413</c> answer of a body over its route's limit.</summary>
    internal static IResult PayloadTooLarge() =>
        ProblemResults.Problem(
            StatusCodes.Status413PayloadTooLarge,
            CollectionFailureText.PayloadTooLargeTitle,
            ProblemTypes.PayloadTooLarge,
            ProblemDetailsInstances.AppApi);

    private static IResult Invalid(IReadOnlyDictionary<string, IReadOnlyList<string>> errors) =>
        ProblemResults.ValidationProblem(
            errors.ToDictionary(static entry => entry.Key, static entry => entry.Value.ToArray(), StringComparer.Ordinal),
            CollectionFailureText.InvalidImportTitle,
            ProblemTypes.Validation,
            ProblemDetailsInstances.AppApi);

    private static CollectionFormatRegistry Registry(HttpContext context) =>
        context.RequestServices.GetRequiredService<CollectionFormatRegistry>();

    private static CollectionImportPipeline Pipeline(HttpContext context) =>
        context.RequestServices.GetRequiredService<CollectionImportPipeline>();

    /// <summary>
    /// The route's request size limit, which the server enforces while the body is read,
    /// and its <c>413</c>.
    /// </summary>
    internal static RouteHandlerBuilder WithBodyLimit(this RouteHandlerBuilder builder, int limit) =>
        builder
            .WithMetadata(new RequestSizeLimitAttribute(limit))
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge);

    /// <summary>
    /// Documents the <c>format</c> path parameter as a string enum of the registered import ids,
    /// and the required multipart body: one <c>file</c> part, one <c>mode</c> field, on apply one
    /// <c>previewFingerprint</c> field, and the optional <c>noAccountIds</c> field of
    /// <c>grimoire-backup</c> (No-Account Choice).
    /// </summary>
    private static RouteHandlerBuilder DescribesImport(this RouteHandlerBuilder builder, string[] formatIds, string modes, bool apply) =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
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

            var properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
            {
                [CollectionImportBodies.FileField] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Format = "binary",
                    Description = "One file of the format named by the path; its raw bytes are read."
                },
                [CollectionImportBodies.ModeField] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Description = $"One of the format's import modes: {modes}."
                },
                [CollectionImportBodies.NoAccountIdsField] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Enum = [(JsonNode)JsonValue.Create(CollectionImportPlanInput.UseIds), (JsonNode)JsonValue.Create(CollectionImportPlanInput.NewIds)],
                    Description =
                        "Only for grimoire-backup, at most once: for a backup that names no account, use its copy ids " +
                        "(use, the default when absent) or add every copy as new (new). Any noAccountIds part on another format is invalid."
                }
            };
            var required = new HashSet<string>(StringComparer.Ordinal) { CollectionImportBodies.FileField, CollectionImportBodies.ModeField };
            if (apply)
            {
                properties[CollectionImportBodies.PreviewFingerprintField] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Description = "The preview's fingerprint: 64 lowercase hex characters."
                };
                required.Add(CollectionImportBodies.PreviewFingerprintField);
            }

            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
                {
                    [MultipartContentType] = new OpenApiMediaType
                    {
                        Schema = new OpenApiSchema { Type = JsonSchemaType.Object, Required = required, Properties = properties }
                    }
                }
            };
            return Task.CompletedTask;
        });
}
