using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Grimoire.Server.Features.Accounts.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Grimoire.Server.Http;

/// <summary>
/// Configures the two deterministic OpenAPI 3.1 documents. Both are generated at build
/// time into <c>obj/openapi</c> and compared with their checked-in copies:
/// <list type="bullet">
/// <item>the application document (<see cref="DocumentName"/>,
/// <c>openapi/grimoire.json</c>): every <c>/app-api</c>, <c>/auth</c>, and
/// <c>/health</c> operation, the source of the browser contract;</item>
/// <item>the public document (<see cref="PublicDocumentName"/>,
/// <c>openapi/grimoire-public.json</c>): <c>GET /api/health</c> and every implemented
/// <c>/api/v1</c> operation, served at <c>/api/openapi</c>; every response declares the
/// <c>X-Trace-Id</c> header.</item>
/// </list>
/// An endpoint joins the public document only through
/// <c>.WithGroupName(OpenApiDocuments.PublicDocumentName)</c>, and each document includes
/// only its own group, so no operation appears in both.
/// </summary>
internal static class OpenApiDocuments
{
    public const string DocumentName = "v1";
    public const string PublicDocumentName = "public";
    public const string AccountTag = "Account";
    public const string AdminTag = "Admin";
    public const string AnalyticsTag = "Analytics";
    public const string CatalogTag = "Catalog";
    public const string CollectionTag = "Collection";
    public const string DecksTag = "Decks";
    public const string ExternalSignInTag = "ExternalSignIn";
    public const string HealthTag = "Health";
    public const string PlaytestsTag = "Playtests";
    public const string ProblemTypesExtension = "x-grimoire-problem-types";
    public const string RedirectLocationsExtension = "x-grimoire-redirect-locations";

    /// <summary>The public document's OAuth 2.0 security scheme.</summary>
    public const string OAuthSchemeName = "oauth2";

    private const string TraceIdMember = ProblemResults.TraceIdMember;
    private const string DocumentTitle = "Grimoire Application API";
    private const string DocumentVersion = "1";
    private const string DocumentDescription =
        "Grimoire application operations. Operations tagged Account, Analytics, Catalog, Collection, Decks, and Playtests serve " +
        "the first-party browser under /app-api. Operations tagged ExternalSignIn are browser " +
        "form posts and redirects under /auth for upstream OpenID Connect providers. None of them is part " +
        "of the versioned /api/v1 contract, which the public document at /api/openapi describes.";

    private const string PublicDocumentTitle = "Grimoire API";
    private const string PublicDocumentVersion = "v1";
    private const string PublicDocumentDescription =
        "Versioned REST API for Grimoire. API access uses OAuth 2.0 bearer access tokens that Grimoire " +
        "issues through the authorization-code flow with PKCE.";

    /// <summary>The seven public scopes and their descriptions, in <see cref="ApiScopes.All"/> order.</summary>
    private static readonly (string Scope, string Description)[] PublicScopes =
    [
        (ApiScopes.OpenId, "OpenID Connect identity scope"),
        (ApiScopes.Profile, "Basic profile claims"),
        (ApiScopes.Email, "Email address claims"),
        (ApiScopes.CardsRead, "Read collection cards"),
        (ApiScopes.CardsWrite, "Create, update, and delete collection cards"),
        (ApiScopes.CatalogRead, "Read MTG catalog data"),
        (ApiScopes.CatalogAdmin, "Run privileged MTG catalog imports")
    ];

    public static IServiceCollection AddGrimoireOpenApi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOpenApi(DocumentName, static options =>
        {
            ConfigureShared(options);
            options.ShouldInclude = static description => description.GroupName is null;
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
                        Name = AdminTag,
                        Description = "Internal-administrator catalog operations for the signed-in browser: the operator console, imports, pricing, job recovery, product access, and analytics usage. Not /api/v1."
                    },
                    new()
                    {
                        Name = AnalyticsTag,
                        Description = "The signed-in user's analytics for the browser: the dashboard and product events. Not /api/v1."
                    },
                    new()
                    {
                        Name = CatalogTag,
                        Description = "MTG catalog reads for the signed-in browser. Not /api/v1."
                    },
                    new()
                    {
                        Name = CollectionTag,
                        Description = "The signed-in user's collection for the browser. Not /api/v1."
                    },
                    new()
                    {
                        Name = DecksTag,
                        Description = "The signed-in user's decks for the browser: construction, import, and the workspace report. Not /api/v1."
                    },
                    new()
                    {
                        Name = ExternalSignInTag,
                        Description = "Browser form posts and redirects for upstream OpenID Connect sign-in and linking. Never fetched. Not /api/v1."
                    },
                    new()
                    {
                        Name = HealthTag,
                        Description = "Process liveness and readiness."
                    },
                    new()
                    {
                        Name = PlaytestsTag,
                        Description = "The signed-in user's Commander playtests for the browser: setup, readiness, sessions, and commands. Not /api/v1."
                    }
                };

                SortPaths(document);
                SortSchemas(document);

                return Task.CompletedTask;
            });
        });

        services.AddOpenApi(PublicDocumentName, static options =>
        {
            ConfigureShared(options);
            options.ShouldInclude = static description =>
                string.Equals(description.GroupName, PublicDocumentName, StringComparison.Ordinal);
            options.AddOperationTransformer(static (operation, context, _) =>
            {
                DescribeBearerSecurity(operation, context);
                return Task.CompletedTask;
            });
            options.AddDocumentTransformer(static (document, _, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = PublicDocumentTitle,
                    Version = PublicDocumentVersion,
                    Description = PublicDocumentDescription
                };
                document.Servers = [];
                document.Tags = new HashSet<OpenApiTag>
                {
                    new()
                    {
                        Name = AdminTag,
                        Description = "Privileged MTG catalog imports. Requires the catalog:admin scope and an internal administrator."
                    },
                    new()
                    {
                        Name = CatalogTag,
                        Description = "MTG catalog reads. Requires the catalog:read scope."
                    },
                    new()
                    {
                        Name = CollectionTag,
                        Description = "The resource owner's collection cards. Requires the cards:read or cards:write scope."
                    },
                    new()
                    {
                        Name = HealthTag,
                        Description = "Lightweight service health. No authentication."
                    }
                };
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal)
                {
                    [OAuthSchemeName] = new OpenApiSecurityScheme
                    {
                        Type = SecuritySchemeType.OAuth2,
                        Description = "The authorization-code flow with PKCE, issued by Grimoire.",
                        Flows = new OpenApiOAuthFlows
                        {
                            AuthorizationCode = new OpenApiOAuthFlow
                            {
                                AuthorizationUrl = new Uri("/openid/authorize", UriKind.Relative),
                                TokenUrl = new Uri("/oauth/token", UriKind.Relative),
                                Scopes = PublicScopes.ToDictionary(
                                    static entry => entry.Scope,
                                    static entry => entry.Description,
                                    StringComparer.Ordinal)
                            }
                        }
                    }
                };

                DescribeTraceIdHeaders(document);
                SortPaths(document);
                SortSchemas(document);

                return Task.CompletedTask;
            });
        });

        return services;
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

    /// <summary>The schema and operation rules both documents share.</summary>
    private static void ConfigureShared(OpenApiOptions options)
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

            DescribeWireHints(schema, context);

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
                // AddGrimoireProblemDetails adds traceId to every problem.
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
            DescribeProblemTypes(operation, context.Description.ActionDescriptor.EndpointMetadata);
            DescribeRedirects(operation, context.Description.ActionDescriptor.EndpointMetadata);
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// Member-level wire shapes the schema exporter cannot see: a
    /// <see cref="DecimalStringJsonConverter"/> member is a decimal string or <c>null</c>,
    /// and a <see cref="RawJsonObjectAttribute"/> member is an object.
    /// </summary>
    private static void DescribeWireHints(OpenApiSchema schema, OpenApiSchemaTransformerContext context)
    {
        if (context.JsonPropertyInfo is not { } property)
        {
            return;
        }

        if (property.CustomConverter is DecimalStringJsonConverter)
        {
            schema.Type = JsonSchemaType.String | JsonSchemaType.Null;
            schema.Format = null;
            schema.Pattern = DecimalStringJsonConverter.Pattern;
            schema.Description = "A decimal string that keeps its stored scale, or null.";
        }
        else if (property.AttributeProvider?.IsDefined(typeof(RawJsonObjectAttribute), inherit: true) == true)
        {
            schema.Type = JsonSchemaType.Object;
        }
    }

    /// <summary>
    /// Every public operation protected by an <c>ApiScope:&lt;scope&gt;</c> policy requires
    /// those scopes through the <see cref="OAuthSchemeName"/> scheme.
    /// </summary>
    private static void DescribeBearerSecurity(OpenApiOperation operation, OpenApiOperationTransformerContext context)
    {
        string[] scopes =
        [
            .. context.Description.ActionDescriptor.EndpointMetadata
                .OfType<IAuthorizeData>()
                .Select(static data => data.Policy)
                .OfType<string>()
                .Where(static policy => policy.StartsWith(AccountsPolicies.ApiScopePrefix, StringComparison.Ordinal))
                .Select(static policy => policy[AccountsPolicies.ApiScopePrefix.Length..])
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
        ];
        if (scopes.Length == 0)
        {
            return;
        }

        operation.Security =
        [
            new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(OAuthSchemeName, context.Document)] = [.. scopes]
            }
        ];
    }

    /// <summary>
    /// Every public response carries <see cref="ProblemResults.TraceIdHeader"/>,
    /// which correlates it with the request log while the body stays the fixed envelope.
    /// </summary>
    private static void DescribeTraceIdHeaders(OpenApiDocument document)
    {
        foreach (var operation in (document.Paths ?? new OpenApiPaths()).Values
                     .SelectMany(static item => item.Operations?.Values.AsEnumerable() ?? []))
        {
            foreach (var response in (operation.Responses ?? new OpenApiResponses()).Values.OfType<OpenApiResponse>())
            {
                response.Headers ??= new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal);
                response.Headers[ProblemResults.TraceIdHeader] = new OpenApiHeader
                {
                    Description = "The request's trace identifier, as the request log records it.",
                    Required = true,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                };
            }
        }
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

    private sealed record ProblemTypesMetadata(int StatusCode, IReadOnlyList<string> Types);

    private sealed record RedirectLocationsMetadata(int StatusCode, string Description, IReadOnlyList<string> Locations);
}
