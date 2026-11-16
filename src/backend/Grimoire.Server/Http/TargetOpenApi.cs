using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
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
    public const string AccountTag = "Account";
    public const string BootstrapTag = "Bootstrap";
    public const string ExternalSignInTag = "ExternalSignIn";
    public const string HealthTag = "Health";
    public const string BootstrapExtension = "x-grimoire-bootstrap";
    public const string ProblemTypesExtension = "x-grimoire-problem-types";
    public const string RedirectLocationsExtension = "x-grimoire-redirect-locations";

    private const string TraceIdMember = TargetProblemResults.TraceIdMember;
    private const string DocumentTitle = "Grimoire Target API";
    private const string DocumentVersion = "bootstrap";
    private const string DocumentDescription =
        "Target-owned operations of the .NET/Vue rewrite. Operations tagged Account serve " +
        "the first-party browser under /app-api. Operations tagged ExternalSignIn are browser " +
        "form posts and redirects under /auth for upstream OpenID Connect providers. Operations tagged Bootstrap are temporary " +
        "evidence for the stack. None of them is part of, or claims ownership of, the versioned " +
        "/api/v1 contract.";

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

                // A member omitted when null is optional, not required-and-nullable.
                if (schema.Required is { Count: > 0 } required)
                {
                    foreach (var property in context.JsonTypeInfo.Properties)
                    {
                        if (property.AttributeProvider?
                                .GetCustomAttributes(typeof(JsonIgnoreAttribute), inherit: true)
                                .OfType<JsonIgnoreAttribute>()
                                .Any(static ignore => ignore.Condition == JsonIgnoreCondition.WhenWritingNull) == true)
                        {
                            required.Remove(property.Name);
                        }
                    }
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

                DescribeProblemTypes(operation, context.Description.ActionDescriptor.EndpointMetadata);
                DescribeRedirects(operation, context.Description.ActionDescriptor.EndpointMetadata);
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
                        Name = AccountTag,
                        Description = "First-party browser session, sign-in, and request-protection operations. Not /api/v1."
                    },
                    new()
                    {
                        Name = BootstrapTag,
                        Description = "Temporary bootstrap operations for signed-in users. Not /api/v1."
                    },
                    new()
                    {
                        Name = ExternalSignInTag,
                        Description = "Browser form posts and redirects for upstream OpenID Connect sign-in and linking. Never fetched. Not /api/v1."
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

    /// <summary>
    /// Names the Problem Details <c>type</c> URNs a declared problem response can carry.
    /// The generated document lists them in that response's description and in its
    /// <c>x-grimoire-problem-types</c> array, so a client maps each one explicitly.
    /// </summary>
    public static TBuilder WithProblemTypes<TBuilder>(this TBuilder builder, int statusCode, params string[] types)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(types);

        return builder.WithMetadata(new ProblemTypesMetadata(statusCode, [.. types]));
    }

    /// <summary>
    /// Names the fixed local locations a declared redirect response can send the browser
    /// to. The generated document gives that response a <c>Location</c> header, lists the
    /// locations in its description, and in its <c>x-grimoire-redirect-locations</c> array.
    /// </summary>
    public static TBuilder WithRedirectLocations<TBuilder>(
        this TBuilder builder,
        int statusCode,
        string description,
        params string[] locations)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(locations);

        return builder.WithMetadata(new RedirectLocationsMetadata(statusCode, description, [.. locations]));
    }

    private static void DescribeRedirects(OpenApiOperation operation, IList<object> metadata)
    {
        foreach (var redirect in metadata.OfType<RedirectLocationsMetadata>().OrderBy(static entry => entry.StatusCode))
        {
            var key = redirect.StatusCode.ToString(CultureInfo.InvariantCulture);
            if (operation.Responses?.TryGetValue(key, out var declared) is not true ||
                declared is not OpenApiResponse response)
            {
                throw new InvalidOperationException(
                    $"Redirect locations are named for {key}, but the operation declares no {key} response.");
            }

            response.Description = redirect.Locations.Count == 0
                ? redirect.Description
                : $"{redirect.Description} Locations: {string.Join(", ", redirect.Locations)}.";
            response.Headers ??= new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal);
            response.Headers["Location"] = new OpenApiHeader
            {
                Description = redirect.Description,
                Required = true,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }
            };
            if (redirect.Locations.Count > 0)
            {
                response.Extensions ??= new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal);
                response.Extensions[RedirectLocationsExtension] = new JsonNodeExtension(
                    new JsonArray([.. redirect.Locations.Select(static location => (JsonNode?)JsonValue.Create(location))]));
            }
        }
    }

    private static void DescribeProblemTypes(OpenApiOperation operation, IList<object> metadata)
    {
        foreach (var group in metadata
                     .OfType<ProblemTypesMetadata>()
                     .GroupBy(static entry => entry.StatusCode)
                     .OrderBy(static group => group.Key))
        {
            var key = group.Key.ToString(CultureInfo.InvariantCulture);
            if (operation.Responses?.TryGetValue(key, out var declared) is not true ||
                declared is not OpenApiResponse response)
            {
                throw new InvalidOperationException(
                    $"Problem types are named for {key}, but the operation declares no {key} response.");
            }

            var types = group.SelectMany(static entry => entry.Types).Distinct(StringComparer.Ordinal).ToArray();
            response.Description = $"{response.Description}. Problem types: {string.Join(", ", types)}.";
            response.Extensions ??= new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal);
            response.Extensions[ProblemTypesExtension] = new JsonNodeExtension(
                new JsonArray([.. types.Select(static type => (JsonNode?)JsonValue.Create(type))]));
        }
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

    private sealed record ProblemTypesMetadata(int StatusCode, IReadOnlyList<string> Types);

    private sealed record RedirectLocationsMetadata(int StatusCode, string Description, IReadOnlyList<string> Locations);
}
