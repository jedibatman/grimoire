using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;

namespace Grimoire.Server.IntegrationTests.OpenApi;

/// <summary>
/// The checked-in public document, <c>openapi/grimoire-public.json</c> (design
/// Decision 7): its separation from the application document, its security scheme and
/// operations, and that <c>/api/openapi</c> serves exactly its bytes. The server build
/// regenerates it and fails on any byte difference.
/// </summary>
public sealed class PublicOpenApiDocumentTests
{
    private const string Cards = "/api/v1/catalog/mtg/cards";
    private const string Card = "/api/v1/catalog/mtg/cards/{id}";
    private const string CardPrints = "/api/v1/catalog/mtg/cards/{id}/prints";
    private const string Print = "/api/v1/catalog/mtg/prints/{id}";
    private const string AdminImport = "/api/v1/admin/catalog/mtg/import";

    [Fact]
    public void DocumentIsOpenApi31WithoutServersOrMachineValues()
    {
        using var document = PublicOpenApiDocument.Load();
        var root = document.RootElement;
        var text = PublicOpenApiDocument.ReadText();

        Assert.StartsWith("3.1.", root.GetProperty("openapi").GetString(), StringComparison.Ordinal);
        Assert.Equal("Grimoire API", root.GetProperty("info").GetProperty("title").GetString());
        Assert.Equal("v1", root.GetProperty("info").GetProperty("version").GetString());
        Assert.False(root.TryGetProperty("servers", out _));
        Assert.DoesNotContain("localhost", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/Users/", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The public document holds only <c>GET /api/health</c> and the implemented
    /// <c>/api/v1</c> operations; the application document holds none of them. Neither
    /// describes <c>/api/openapi</c> or a fallback.
    /// </summary>
    [Fact]
    public void DocumentsAreSeparate()
    {
        using var publicDocument = PublicOpenApiDocument.Load();
        using var applicationDocument = TargetOpenApiDocument.Load();
        string[] publicPaths = [.. publicDocument.RootElement.GetProperty("paths").EnumerateObject().Select(static path => path.Name)];
        string[] applicationPaths = [.. applicationDocument.RootElement.GetProperty("paths").EnumerateObject().Select(static path => path.Name)];

        Assert.Equal(["/api/health", AdminImport, Cards, Card, CardPrints, Print], publicPaths);
        Assert.Empty(publicPaths.Intersect(applicationPaths, StringComparer.Ordinal));
        Assert.DoesNotContain(applicationPaths, static path => path.StartsWith("/api/", StringComparison.Ordinal));
        foreach (var paths in new[] { publicPaths, applicationPaths })
        {
            Assert.DoesNotContain("/api/openapi", paths);
            Assert.DoesNotContain(paths, static path => path.Contains("**", StringComparison.Ordinal));
        }

        Assert.DoesNotContain("/app-api", PublicOpenApiDocument.ReadText(), StringComparison.Ordinal);
        Assert.DoesNotContain("problem+json", PublicOpenApiDocument.ReadText(), StringComparison.Ordinal);
        Assert.False(
            applicationDocument.RootElement.GetProperty("components").TryGetProperty("securitySchemes", out _),
            "The application document is session-only.");
    }

    /// <summary>
    /// The public document describes only public REST operations: no browser-session,
    /// sign-in, protocol, health-probe, development, or documentation route, and no
    /// operation outside <c>/api/health</c> and <c>/api/v1</c> (public-api <c>Read the
    /// public document anonymously</c>).
    /// </summary>
    [Fact]
    public void DocumentHasNoBrowserProtocolOrDocumentationRoute()
    {
        using var document = PublicOpenApiDocument.Load();
        string[] paths = [.. document.RootElement.GetProperty("paths").EnumerateObject().Select(static path => path.Name)];

        Assert.All(paths, static path => Assert.True(
            path == "/api/health" || path.StartsWith("/api/v1/", StringComparison.Ordinal),
            $"{path} is not a public REST operation."));
        foreach (var forbidden in new[]
                 {
                     "/app-api", "/auth/", "/oauth/", "/openid/", "/.well-known", "/health/", "/dev/", "/users/",
                     "/api/docs", "/api/openapi", "/bootstrap"
                 })
        {
            Assert.DoesNotContain(paths, path => path.Contains(forbidden, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void DocumentDeclaresTheAuthorizationCodeSchemeWithEveryPublicScope()
    {
        using var document = PublicOpenApiDocument.Load();
        var scheme = document.RootElement
            .GetProperty("components")
            .GetProperty("securitySchemes")
            .GetProperty("oauth2");
        var flow = scheme.GetProperty("flows").GetProperty("authorizationCode");

        Assert.Equal("oauth2", scheme.GetProperty("type").GetString());
        Assert.Equal(["authorizationCode"], scheme.GetProperty("flows").EnumerateObject().Select(static entry => entry.Name));
        Assert.Equal("/openid/authorize", flow.GetProperty("authorizationUrl").GetString());
        Assert.Equal("/oauth/token", flow.GetProperty("tokenUrl").GetString());
        Assert.Equal(
            ["openid", "profile", "email", "cards:read", "cards:write", "catalog:read", "catalog:admin"],
            flow.GetProperty("scopes").EnumerateObject().Select(static entry => entry.Name));
    }

    /// <summary>
    /// Every catalog operation names its Phoenix operation id, requires <c>catalog:read</c>,
    /// answers JSON only, and declares the failure statuses the transport can produce.
    /// </summary>
    [Fact]
    public void CatalogOperationsDeclareScopeAndStatuses()
    {
        using var document = PublicOpenApiDocument.Load();
        var paths = document.RootElement.GetProperty("paths");
        var expected = new (string Path, string OperationId, string[] Statuses)[]
        {
            (Cards, "searchCatalogCards", ["200", "400", "401", "403", "503"]),
            (Card, "getCatalogCard", ["200", "400", "401", "403", "404", "503"]),
            (CardPrints, "listCatalogCardPrints", ["200", "400", "401", "403", "404", "503"]),
            (Print, "getCatalogPrint", ["200", "400", "401", "403", "404", "503"])
        };

        foreach (var (path, operationId, statuses) in expected)
        {
            var operation = paths.GetProperty(path).GetProperty("get");
            Assert.Equal(operationId, operation.GetProperty("operationId").GetString());
            Assert.Equal(["Catalog"], operation.GetProperty("tags").EnumerateArray().Select(static tag => tag.GetString()));
            var requirement = Assert.Single(operation.GetProperty("security").EnumerateArray());
            Assert.Equal(["catalog:read"], requirement.GetProperty("oauth2").EnumerateArray().Select(static scope => scope.GetString()));
            var responses = operation.GetProperty("responses");
            Assert.Equal(statuses, responses.EnumerateObject().Select(static response => response.Name));
            foreach (var response in responses.EnumerateObject())
            {
                Assert.Equal(
                    ["application/json"],
                    response.Value.GetProperty("content").EnumerateObject().Select(static content => content.Name));
            }

            foreach (var failure in statuses.Where(static status => status != "200"))
            {
                Assert.Equal(
                    "#/components/schemas/PublicApiErrorResponse",
                    responses.GetProperty(failure).GetProperty("content").GetProperty("application/json")
                        .GetProperty("schema").GetProperty("$ref").GetString());
            }
        }

        var health = paths.GetProperty("/api/health").GetProperty("get");
        Assert.False(health.TryGetProperty("security", out _));
        Assert.Equal(["200"], health.GetProperty("responses").EnumerateObject().Select(static response => response.Name));
    }

    /// <summary>
    /// The administrator import (public-api <c>Administrator Catalog Import Contract</c>):
    /// Phoenix's operation id, the <c>catalog:admin</c> scope, a required JSON
    /// <c>CatalogImportRequest</c>, the <c>202</c> summary envelope, the Phoenix error
    /// envelope for every refusal, and the field-keyed <c>422</c>.
    /// </summary>
    [Fact]
    public void AdministratorImportDeclaresScopeBodyAndStatuses()
    {
        using var document = PublicOpenApiDocument.Load();
        var operation = document.RootElement.GetProperty("paths").GetProperty(AdminImport).GetProperty("post");
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        Assert.Equal("adminImportCatalog", operation.GetProperty("operationId").GetString());
        Assert.Equal(["Admin"], operation.GetProperty("tags").EnumerateArray().Select(static tag => tag.GetString()));
        var requirement = Assert.Single(operation.GetProperty("security").EnumerateArray());
        Assert.Equal(["catalog:admin"], requirement.GetProperty("oauth2").EnumerateArray().Select(static scope => scope.GetString()));
        var body = operation.GetProperty("requestBody");
        Assert.True(body.GetProperty("required").GetBoolean());
        Assert.Equal(
            "#/components/schemas/CatalogImportRequest",
            Assert.Single(body.GetProperty("content").EnumerateObject()).Value.GetProperty("schema").GetProperty("$ref").GetString());

        var responses = operation.GetProperty("responses");
        Assert.Equal(["202", "400", "401", "403", "413", "415", "422"], responses.EnumerateObject().Select(static response => response.Name));
        string SchemaOf(string status) =>
            Assert.Single(responses.GetProperty(status).GetProperty("content").EnumerateObject(), static content => content.Name == "application/json")
                .Value.GetProperty("schema").GetProperty("$ref").GetString()!;
        Assert.Equal("#/components/schemas/CatalogRefreshJobResponse", SchemaOf("202"));
        Assert.Equal("#/components/schemas/PublicApiValidationErrorResponse", SchemaOf("422"));
        foreach (var status in new[] { "400", "401", "403", "413", "415" })
        {
            Assert.Equal("#/components/schemas/PublicApiErrorResponse", SchemaOf(status));
        }

        var request = schemas.GetProperty("CatalogImportRequest");
        Assert.Equal(["source"], request.GetProperty("required").EnumerateArray().Select(static name => name.GetString()));
        Assert.Equal(
            ["force", "from_file", "sets_from_file", "source"],
            request.GetProperty("properties").EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["seed", "snapshot"],
            schemas.GetProperty("CatalogImportSource").GetProperty("enum").EnumerateArray().Select(static value => value.GetString()));
        Assert.Equal(["data"], schemas.GetProperty("CatalogRefreshJobResponse").GetProperty("required").EnumerateArray().Select(static name => name.GetString()));
        Assert.Equal(["errors"], schemas.GetProperty("PublicApiValidationErrorResponse").GetProperty("required").EnumerateArray().Select(static name => name.GetString()));

        var summary = schemas.GetProperty("CatalogRefreshJobSummary");
        string[] properties = [.. summary.GetProperty("properties").EnumerateObject().Select(static property => property.Name)];
        Assert.Equal(41, properties.Length);
        Assert.Equal(properties.Order(StringComparer.Ordinal), summary.GetProperty("required").EnumerateArray().Select(static name => name.GetString()!).Order(StringComparer.Ordinal));
        Assert.All(properties, static name => Assert.Equal(name.ToLowerInvariant(), name));
        foreach (var computed in new[] { "activity_at", "is_open_failure", "error_summary" })
        {
            Assert.DoesNotContain(computed, properties);
        }

        Assert.Equal(
            ["card_data", "pricing"],
            schemas.GetProperty("CatalogRefreshJobDomain").GetProperty("enum").EnumerateArray().Select(static value => value.GetString()));
    }

    /// <summary>
    /// Every response of every public operation declares the required <c>X-Trace-Id</c>
    /// string header (design Decision 6), so a client can correlate an answer whose body is
    /// the Phoenix-exact envelope.
    /// </summary>
    [Fact]
    public void EveryResponseDeclaresTheTraceIdHeader()
    {
        using var document = PublicOpenApiDocument.Load();
        var declared = 0;

        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject())
            {
                foreach (var response in operation.Value.GetProperty("responses").EnumerateObject())
                {
                    var where = $"{operation.Name} {path.Name} {response.Name}";
                    var header = response.Value.GetProperty("headers").GetProperty("X-Trace-Id");
                    Assert.True(header.GetProperty("required").GetBoolean(), where);
                    Assert.Equal("string", header.GetProperty("schema").GetProperty("type").GetString());
                    declared++;
                }
            }
        }

        // /api/health 200, search's five responses, six on each of the three identifier
        // operations, and the administrator import's seven.
        Assert.Equal(31, declared);
    }

    /// <summary>
    /// The search parameters are the bracket array keys and the bounded scalars; the
    /// identifier operations take one path parameter.
    /// </summary>
    [Fact]
    public void SearchDocumentsBracketArrayParametersAndBounds()
    {
        using var document = PublicOpenApiDocument.Load();
        var paths = document.RootElement.GetProperty("paths");
        var parameters = paths.GetProperty(Cards).GetProperty("get").GetProperty("parameters").EnumerateArray().ToArray();

        Assert.Equal(
            ["q", "page", "sets[]", "rarities[]", "colors[]", "types[]"],
            parameters.Select(static parameter => parameter.GetProperty("name").GetString()));
        Assert.All(parameters, static parameter => Assert.Equal("query", parameter.GetProperty("in").GetString()));
        Assert.Equal(200, parameters[0].GetProperty("schema").GetProperty("maxLength").GetInt32());
        var page = parameters[1].GetProperty("schema");
        Assert.Equal("integer", page.GetProperty("type").GetString());
        Assert.Equal(1, page.GetProperty("minimum").GetInt32());
        Assert.Equal(int.MaxValue, page.GetProperty("maximum").GetInt64());
        Assert.All(parameters[2..], static parameter =>
        {
            Assert.Equal("array", parameter.GetProperty("schema").GetProperty("type").GetString());
            Assert.Equal("string", parameter.GetProperty("schema").GetProperty("items").GetProperty("type").GetString());
        });

        foreach (var path in new[] { Card, CardPrints, Print })
        {
            var parameter = Assert.Single(paths.GetProperty(path).GetProperty("get").GetProperty("parameters").EnumerateArray());
            Assert.Equal("id", parameter.GetProperty("name").GetString());
            Assert.Equal("path", parameter.GetProperty("in").GetString());
            Assert.True(parameter.GetProperty("required").GetBoolean());
        }
    }

    /// <summary>
    /// The wire hints: prices are decimal strings or <c>null</c>, payloads are objects,
    /// <c>cmc</c> is a number or <c>null</c>, and the Oracle-text line keeps <c>blank?</c>.
    /// </summary>
    [Fact]
    public void RepresentationSchemasCarryTheWireHints()
    {
        using var document = PublicOpenApiDocument.Load();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        foreach (var price in schemas.GetProperty("CatalogPrices").GetProperty("properties").EnumerateObject())
        {
            Assert.Equal(["null", "string"], price.Value.GetProperty("type").EnumerateArray().Select(static type => type.GetString()));
            Assert.True(price.Value.TryGetProperty("pattern", out _), $"{price.Name} has no decimal pattern.");
        }

        Assert.Equal(
            ["usd", "usd_foil", "usd_etched", "eur", "eur_foil"],
            schemas.GetProperty("CatalogPricesDisplay").GetProperty("properties").EnumerateObject().Select(static entry => entry.Name));
        Assert.False(schemas.GetProperty("CatalogPricesDisplay").TryGetProperty("required", out _));
        Assert.Contains(
            "blank?",
            schemas.GetProperty("CatalogOracleTextLine").GetProperty("required").EnumerateArray().Select(static name => name.GetString()));
        Assert.Equal(
            ["null", "number"],
            schemas.GetProperty("CatalogSymbolTokenBase").GetProperty("properties").GetProperty("cmc")
                .GetProperty("type").EnumerateArray().Select(static type => type.GetString()));
        Assert.Equal(
            "#/components/schemas/JsonElement",
            schemas.GetProperty("CatalogIndividualPrint").GetProperty("properties").GetProperty("payload")
                .GetProperty("$ref").GetString());
        Assert.Equal("object", schemas.GetProperty("JsonElement").GetProperty("type").GetString());
    }

    /// <summary>Generation is deterministic: paths and schemas are in ordinal order.</summary>
    [Fact]
    public void PathsAndSchemasAreInOrdinalOrder()
    {
        foreach (var load in new Func<JsonDocument>[] { PublicOpenApiDocument.Load, TargetOpenApiDocument.Load })
        {
            using var document = load();
            string[] paths = [.. document.RootElement.GetProperty("paths").EnumerateObject().Select(static path => path.Name)];
            string[] schemas = [.. document.RootElement.GetProperty("components").GetProperty("schemas").EnumerateObject().Select(static schema => schema.Name)];

            Assert.Equal(paths.Order(StringComparer.Ordinal), paths);
            Assert.Equal(schemas.Order(StringComparer.Ordinal), schemas);
        }
    }

    /// <summary><c>/api/openapi</c> serves the committed bytes, anonymously, gate closed or open.</summary>
    [Fact]
    public async Task ServedDocumentIsTheCommittedFile()
    {
        using var factory = TargetWebApplicationFactory.Unreachable(configure: static builder =>
            builder.UseEnvironment(Environments.Production));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/openapi", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        Assert.Equal(
            PublicOpenApiDocument.ReadBytes(),
            await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }
}
