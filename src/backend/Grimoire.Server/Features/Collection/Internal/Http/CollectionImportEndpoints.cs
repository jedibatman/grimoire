using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Collection.Internal.Http;

/// <summary>
/// The browser-only import routes, <c>/app-api/collection/import/**</c>, under the
/// <see cref="AccountsPolicies.AuthenticatedUser"/> session policy, request protection, and
/// Problem Details, in the application document; no bearer transport mirrors them. Each
/// route checks the session (by policy), then the collection gate, then its body: the body
/// limit, then the request members. The service decides everything else.
/// </summary>
internal static class CollectionImportEndpoints
{
    public const string Prefix = "/app-api/collection/import";

    private const string ProblemContentType = "application/problem+json";
    private const string MultipartContentType = "multipart/form-data";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(Prefix)
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireAppApiRequestProtection()
            .WithTags(OpenApiDocuments.CollectionTag);

        group
            .MapPost("/preview", PreviewAsync)
            .WithName("PreviewCollectionImport")
            .WithSummary("Preview one ManaBox CSV export without changing the collection")
            .WithBodyLimit(CollectionImportBodies.PreviewMaxBodyBytes)
            .DescribesUploadBody()
            .Produces<CollectionImportPreviewResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeBrowserFailures()
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.PrincipalChanged);

        group
            .MapPost("/apply", ApplyAsync)
            .WithName("ApplyCollectionImport")
            .WithSummary("Add a held preview's copies after rebuilding and verifying it")
            .WithBodyLimit(CollectionImportBodies.ApplyMaxBodyBytes)
            .DescribesJsonBody<CollectionImportApplyRequestBody>()
            .Produces<CollectionImportApplyResponse>(StatusCodes.Status200OK)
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

    private static async Task<IResult> PreviewAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var transport = CollectionTransport.Browser;
        if (await CollectionEndpoints.GateAsync(context, transport, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (await CollectionImportBodies.ReadAsync(context.Request, CollectionImportBodies.PreviewMaxBodyBytes, cancellationToken)
            is not { } body)
        {
            return PayloadTooLarge();
        }

        if (await CollectionImportBodies.ReadFilesAsync(context.Request, body, cancellationToken) is not { } files)
        {
            return PayloadTooLarge();
        }

        if (files.Count != 1)
        {
            return Invalid(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                [CollectionImportBodies.FileField] = [files.Count == 0 ? CollectionFailureText.NoFile : CollectionFailureText.TooManyFiles]
            });
        }

        // The file's raw bytes go to the parser, which answers encoding and size itself.
        var preview = await Imports(context).PreviewAsync(files[0], cancellationToken);
        return TypedResults.Ok(CollectionImportPreviewResponse.From(preview));
    }

    private static async Task<IResult> ApplyAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var transport = CollectionTransport.Browser;
        if (await CollectionEndpoints.GateAsync(context, transport, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (await CollectionImportBodies.ReadAsync(context.Request, CollectionImportBodies.ApplyMaxBodyBytes, cancellationToken)
            is not { } body)
        {
            return PayloadTooLarge();
        }

        var (sourceText, previewFingerprint, errors) = CollectionImportBodies.ReadApply(context.Request, body);
        if (errors.Count > 0 || sourceText is null || previewFingerprint is null)
        {
            return Invalid(errors);
        }

        var outcome = await Imports(context).ApplyAsync(
            CollectionEndpoints.OwnerId(context),
            sourceText,
            previewFingerprint,
            transport.Token,
            cancellationToken);
        return outcome switch
        {
            CollectionImportApplyOutcome.Applied applied => TypedResults.Ok(
                new CollectionImportApplyResponse(applied.CopiesAdded, applied.GroupsTouched, applied.RowsSkipped)),
            CollectionImportApplyOutcome.Stale => ProblemResults.Problem(
                StatusCodes.Status409Conflict,
                CollectionFailureText.ImportStaleTitle,
                CollectionProblemTypes.ImportStale,
                ProblemDetailsInstances.AppApi),
            CollectionImportApplyOutcome.Incomplete { Preview: var preview } => ProblemResults.Problem(
                StatusCodes.Status422UnprocessableEntity,
                CollectionFailureText.ImportIncompleteTitle,
                CollectionProblemTypes.ImportIncomplete,
                ProblemDetailsInstances.AppApi,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [CollectionProblemTypes.PreviewMember] = CollectionImportPreviewResponse.From(preview)
                }),
            CollectionImportApplyOutcome.Conflict => transport.Conflict(),
            CollectionImportApplyOutcome.Unavailable { State: var state } =>
                CollectionEndpoints.Unavailable(context, transport, state, "collection_unavailable"),
            _ => throw new InvalidOperationException("Unknown collection import apply outcome.")
        };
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

    private static CollectionImportService Imports(HttpContext context) =>
        context.RequestServices.GetRequiredService<CollectionImportService>();

    /// <summary>
    /// The route's request size limit, which the server enforces while the body is read,
    /// and its <c>413</c>.
    /// </summary>
    internal static RouteHandlerBuilder WithBodyLimit(this RouteHandlerBuilder builder, int limit) =>
        builder
            .WithMetadata(new RequestSizeLimitAttribute(limit))
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge);

    /// <summary>Documents the required multipart body: one <c>file</c> part.</summary>
    private static RouteHandlerBuilder DescribesUploadBody(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(static (operation, _, _) =>
        {
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
                {
                    [MultipartContentType] = new OpenApiMediaType
                    {
                        Schema = new OpenApiSchema
                        {
                            Type = JsonSchemaType.Object,
                            Required = new HashSet<string>(StringComparer.Ordinal) { CollectionImportBodies.FileField },
                            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
                            {
                                [CollectionImportBodies.FileField] = new OpenApiSchema
                                {
                                    Type = JsonSchemaType.String,
                                    Format = "binary",
                                    Description = "One ManaBox CSV export of at most 2 MiB; its raw bytes are parsed."
                                }
                            }
                        }
                    }
                }
            };
            return Task.CompletedTask;
        });
}
