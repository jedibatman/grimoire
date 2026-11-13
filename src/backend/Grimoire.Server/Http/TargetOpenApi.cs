using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Grimoire.Server.Http;

/// <summary>
/// Configures the single deterministic target-owned OpenAPI 3.1 document. The
/// document is generated at build time into <c>obj/openapi</c> and compared with
/// the checked-in <c>openapi/grimoire-target.json</c>.
/// </summary>
internal static class TargetOpenApi
{
    public const string DocumentName = "v1";
    public const string BootstrapTag = "Bootstrap";
    public const string HealthTag = "Health";
    public const string BootstrapExtension = "x-grimoire-bootstrap";

    private const string TraceIdMember = TargetProblemResults.TraceIdMember;
    private const string DocumentTitle = "Grimoire Target API";
    private const string DocumentVersion = "bootstrap";
    private const string DocumentDescription =
        "Target-owned operations of the .NET/Vue rewrite. Operations tagged Bootstrap " +
        "are temporary, Development-only evidence for the stack; they are not part of, " +
        "and claim no ownership of, the versioned /api/v1 contract.";

    public static IServiceCollection AddTargetOpenApi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOpenApi(DocumentName, static options =>
        {
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddSchemaTransformer(static (schema, context, _) =>
            {
                var type = context.JsonTypeInfo.Type;
                if (type.IsEnum && schema.Enum is { Count: > 0 } values && schema.Type is null &&
                    values.All(static value => value?.GetValueKind() == System.Text.Json.JsonValueKind.String))
                {
                    schema.Type = JsonSchemaType.String;
                }

                if ((type == typeof(ProblemDetails) || type == typeof(HttpValidationProblemDetails)) &&
                    schema.Properties is not null)
                {
                    // AddTargetProblemDetails adds traceId to every target problem.
                    schema.Properties[TraceIdMember] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String
                    };
                    schema.Required ??= new HashSet<string>(StringComparer.Ordinal);
                    schema.Required.Add(TraceIdMember);
                }

                return Task.CompletedTask;
            });
            options.AddOperationTransformer(static (operation, context, _) =>
            {
                var isBootstrap = context.Description.ActionDescriptor.EndpointMetadata
                    .OfType<BootstrapOperationMetadata>()
                    .Any();
                if (isBootstrap)
                {
                    operation.Extensions ??= new Dictionary<string, IOpenApiExtension>(
                        StringComparer.Ordinal);
                    operation.Extensions[BootstrapExtension] = new JsonNodeExtension(
                        JsonValue.Create(true));
                }

                return Task.CompletedTask;
            });
            options.AddDocumentTransformer(static (document, _, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = DocumentTitle,
                    Version = DocumentVersion,
                    Description = DocumentDescription
                };
                document.Servers = [];
                document.Tags = new HashSet<OpenApiTag>
                {
                    new()
                    {
                        Name = BootstrapTag,
                        Description = "Development-only bootstrap operations. Not /api/v1."
                    },
                    new()
                    {
                        Name = HealthTag,
                        Description = "Target process liveness and readiness."
                    }
                };

                SortPaths(document);
                SortSchemas(document);

                return Task.CompletedTask;
            });
        });

        return services;
    }

    /// <summary>
    /// Tags the endpoints as bootstrap-only and marks them with
    /// <c>x-grimoire-bootstrap: true</c> in the generated document.
    /// </summary>
    public static TBuilder WithBootstrapOperation<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .WithTags(BootstrapTag)
            .WithMetadata(BootstrapOperationMetadata.Instance);
    }

    private static void SortPaths(OpenApiDocument document)
    {
        if (document.Paths is null)
        {
            return;
        }

        var sorted = new OpenApiPaths();
        foreach (var (path, item) in document.Paths.OrderBy(
                     static entry => entry.Key,
                     StringComparer.Ordinal))
        {
            sorted.Add(path, item);
        }

        document.Paths = sorted;
    }

    private static void SortSchemas(OpenApiDocument document)
    {
        if (document.Components?.Schemas is not { Count: > 0 } schemas)
        {
            return;
        }

        document.Components.Schemas = schemas
            .OrderBy(static entry => entry.Key, StringComparer.Ordinal)
            .ToDictionary(
                static entry => entry.Key,
                static entry => entry.Value,
                StringComparer.Ordinal);
    }

    private sealed class BootstrapOperationMetadata
    {
        public static BootstrapOperationMetadata Instance { get; } = new();
    }
}
