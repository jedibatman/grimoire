using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi;

/// <summary>
/// Asserts the checked-in target OpenAPI document. The server build regenerates the
/// document and fails on any byte difference, so these assertions describe the
/// document the running application produces.
/// </summary>
public sealed class TargetOpenApiDocumentTests
{
    private static readonly string[] ExpectedPaths =
    [
        "/app-api/account/access-requests",
        "/app-api/account/antiforgery",
        "/app-api/account/email-changes",
        "/app-api/account/email-changes/consume",
        "/app-api/account/locale",
        "/app-api/account/magic-links/consume",
        "/app-api/account/password",
        "/app-api/account/password-sessions",
        "/app-api/account/session",
        "/app-api/account/settings",
        "/app-api/bootstrap/catalog/cards",
        "/app-api/bootstrap/catalog/cards/{id}",
        "/health/live",
        "/health/ready"
    ];

    [Fact]
    public void DocumentIsOpenApi31WithoutServersOrMachineValues()
    {
        using var document = TargetOpenApiDocument.Load();
        var root = document.RootElement;
        var text = TargetOpenApiDocument.ReadText();

        Assert.StartsWith("3.1.", root.GetProperty("openapi").GetString(), StringComparison.Ordinal);
        Assert.False(root.TryGetProperty("servers", out _));
        Assert.Contains("/api/v1", root.GetProperty("info").GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("localhost", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/Users/", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentCoversOnlyTargetOwnedAccountHealthAndBootstrapOperations()
    {
        using var document = TargetOpenApiDocument.Load();
        var paths = document.RootElement
            .GetProperty("paths")
            .EnumerateObject()
            .Select(static path => path.Name)
            .ToArray();

        Assert.Equal(ExpectedPaths, paths);
        Assert.DoesNotContain(paths, static path => path.StartsWith("/api/", StringComparison.Ordinal));
        Assert.DoesNotContain(paths, static path => path.Contains("**", StringComparison.Ordinal));
    }

    [Fact]
    public void BootstrapOperationsAreMarkedAndAccountAndHealthOperationsAreNot()
    {
        using var document = TargetOpenApiDocument.Load();

        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject())
            {
                var tags = operation.Value
                    .GetProperty("tags")
                    .EnumerateArray()
                    .Select(static tag => tag.GetString()!)
                    .ToArray();
                var isBootstrap = operation.Value.TryGetProperty("x-grimoire-bootstrap", out var marker);

                if (path.Name.StartsWith("/app-api/bootstrap/", StringComparison.Ordinal))
                {
                    Assert.True(isBootstrap, $"{path.Name} lacks the bootstrap marker.");
                    Assert.Equal(JsonValueKind.True, marker.ValueKind);
                    Assert.Equal(["Bootstrap"], tags);
                    Assert.Contains("503", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                    Assert.Contains("401", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                }
                else if (path.Name.StartsWith("/app-api/account/", StringComparison.Ordinal))
                {
                    Assert.False(isBootstrap, $"{path.Name} must not carry the bootstrap marker.");
                    Assert.Equal(["Account"], tags);
                    Assert.Contains("503", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                }
                else
                {
                    Assert.False(isBootstrap, $"{path.Name} must not carry the bootstrap marker.");
                    Assert.Equal(["Health"], tags);
                }
            }
        }
    }

    /// <summary>
    /// The account operations and transport shapes the browser schema is generated from.
    /// Anonymous session status omits the user members, so only two are required.
    /// </summary>
    [Fact]
    public void AccountOperationsDocumentTheBrowserContract()
    {
        using var document = TargetOpenApiDocument.Load();
        var paths = document.RootElement.GetProperty("paths");
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        string[] Operation(string path, string method) =>
        [
            paths.GetProperty(path).GetProperty(method).GetProperty("operationId").GetString()!,
            .. paths.GetProperty(path).GetProperty(method).GetProperty("responses").EnumerateObject().Select(static r => r.Name)
        ];

        Assert.Equal(["GetAccountSession", "200", "503"], Operation("/app-api/account/session", "get"));
        Assert.Equal(["DeleteAccountSession", "204", "400", "503"], Operation("/app-api/account/session", "delete"));
        Assert.Equal(["GetAccountAntiforgeryToken", "200", "503"], Operation("/app-api/account/antiforgery", "get"));
        Assert.Equal(
            ["CreateAccountAccessRequest", "202", "400", "413", "429", "503"],
            Operation("/app-api/account/access-requests", "post"));
        Assert.Equal(
            ["ConsumeAccountMagicLink", "200", "400", "413", "503"],
            Operation("/app-api/account/magic-links/consume", "post"));
        Assert.Equal(
            ["CreateAccountPasswordSession", "200", "400", "401", "413", "429", "503"],
            Operation("/app-api/account/password-sessions", "post"));
        Assert.Equal(
            ["ReplaceAccountPassword", "204", "400", "401", "403", "409", "413", "503"],
            Operation("/app-api/account/password", "post"));
        Assert.Equal(["GetAccountSettings", "200", "401", "403", "503"], Operation("/app-api/account/settings", "get"));
        Assert.Equal(
            ["UpdateAccountLocale", "204", "400", "401", "403", "409", "413", "503"],
            Operation("/app-api/account/locale", "put"));
        Assert.Equal(
            ["CreateAccountEmailChange", "202", "400", "401", "403", "409", "413", "429", "503"],
            Operation("/app-api/account/email-changes", "post"));
        Assert.Equal(
            ["ConsumeAccountEmailChange", "204", "400", "401", "403", "413", "503"],
            Operation("/app-api/account/email-changes/consume", "post"));

        string[] Required(string schema) =>
            [.. schemas.GetProperty(schema).GetProperty("required").EnumerateArray().Select(static name => name.GetString()!)];

        Assert.Equal(["authenticated", "providers"], Required("AccountSessionStatus"));
        Assert.Equal(
            ["authenticated", "email", "providers", "recentAuthenticationExpiresAt", "userId"],
            schemas.GetProperty("AccountSessionStatus").GetProperty("properties").EnumerateObject()
                .Select(static property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["slug", "label"], Required("AccountExternalProvider"));
        Assert.Equal(["token", "headerName", "formFieldName"], Required("AccountAntiforgeryToken"));
        Assert.Equal(["email"], Required("AccountAccessRequest"));
        Assert.Equal(["token"], Required("AccountMagicLinkConsumption"));
        Assert.Equal(["userId", "next"], Required("AccountSignIn"));
        Assert.Equal(["email", "password"], Required("AccountPasswordSessionRequest"));
        Assert.Equal(["password"], Required("AccountPasswordReplacement"));
        Assert.Equal(["email", "locale", "identities", "linkableProviders"], Required("AccountSettings"));
        Assert.Equal(["id", "provider", "label", "email"], Required("AccountLinkedIdentity"));
        Assert.Equal(["locale"], Required("AccountLocalePreference"));
        Assert.Equal(["email"], Required("AccountEmailChangeRequest"));
        Assert.Equal(["token"], Required("AccountEmailChangeConsumption"));
        Assert.Equal(
            ["en-US", "en-GB"],
            schemas.GetProperty("AccountLocale").GetProperty("enum").EnumerateArray().Select(static value => value.GetString()!));
    }

    /// <summary>
    /// Every problem response of an app-api operation names the <c>type</c> URNs it can
    /// carry, in its description and in <c>x-grimoire-problem-types</c>, so the browser
    /// maps each one without reading server code.
    /// </summary>
    [Fact]
    public void AppApiProblemResponsesNameTheirProblemTypes()
    {
        using var document = TargetOpenApiDocument.Load();
        var paths = document.RootElement.GetProperty("paths");
        var expected = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["get /app-api/account/session 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["delete /app-api/account/session 400"] = ["urn:grimoire:problem:antiforgery"],
            ["delete /app-api/account/session 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/account/antiforgery 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/account/access-requests 400"] =
                ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/account/access-requests 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/account/access-requests 429"] = ["urn:grimoire:problem:rate-limited"],
            ["post /app-api/account/access-requests 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/account/magic-links/consume 400"] =
                ["urn:grimoire:problem:invalid-link", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/account/magic-links/consume 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/account/magic-links/consume 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/account/password-sessions 400"] = ["urn:grimoire:problem:antiforgery"],
            ["post /app-api/account/password-sessions 401"] = ["urn:grimoire:problem:invalid-credentials"],
            ["post /app-api/account/password-sessions 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/account/password-sessions 429"] = ["urn:grimoire:problem:rate-limited"],
            ["post /app-api/account/password-sessions 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/account/settings 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/account/settings 403"] = ["urn:grimoire:problem:reauthentication-required"],
            ["get /app-api/account/settings 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/account/email-changes/consume 400"] =
                ["urn:grimoire:problem:invalid-link", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/account/email-changes/consume 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/account/email-changes/consume 403"] = ["urn:grimoire:problem:reauthentication-required"],
            ["post /app-api/account/email-changes/consume 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/account/email-changes/consume 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/account/password 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/account/password 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/account/password 403"] = ["urn:grimoire:problem:reauthentication-required"],
            ["post /app-api/account/password 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/account/password 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/account/password 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["put /app-api/account/locale 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["put /app-api/account/locale 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["put /app-api/account/locale 403"] = ["urn:grimoire:problem:reauthentication-required"],
            ["put /app-api/account/locale 409"] = ["urn:grimoire:problem:principal-changed"],
            ["put /app-api/account/locale 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["put /app-api/account/locale 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/account/email-changes 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/account/email-changes 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/account/email-changes 403"] = ["urn:grimoire:problem:reauthentication-required"],
            ["post /app-api/account/email-changes 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/account/email-changes 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/account/email-changes 429"] = ["urn:grimoire:problem:rate-limited"],
            ["post /app-api/account/email-changes 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/bootstrap/catalog/cards 400"] = ["urn:grimoire:problem:validation"],
            ["get /app-api/bootstrap/catalog/cards 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/bootstrap/catalog/cards 503"] =
                ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/bootstrap/catalog/cards/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/bootstrap/catalog/cards/{id} 404"] = ["urn:grimoire:problem:catalog-card-not-found"],
            ["get /app-api/bootstrap/catalog/cards/{id} 503"] =
                ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"]
        };

        var actual = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var path in paths.EnumerateObject().Where(static path => path.Name.StartsWith("/app-api/", StringComparison.Ordinal)))
        {
            foreach (var operation in path.Value.EnumerateObject())
            {
                foreach (var response in operation.Value.GetProperty("responses").EnumerateObject()
                             .Where(static response => response.Name[0] is '4' or '5'))
                {
                    var key = $"{operation.Name} {path.Name} {response.Name}";
                    Assert.True(
                        response.Value.TryGetProperty("x-grimoire-problem-types", out var types),
                        $"{key} names no problem types.");
                    actual[key] = [.. types.EnumerateArray().Select(static type => type.GetString()!)];
                    Assert.EndsWith(
                        $"Problem types: {string.Join(", ", actual[key])}.",
                        response.Value.GetProperty("description").GetString(),
                        StringComparison.Ordinal);
                }
            }
        }

        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), actual.Keys.Order(StringComparer.Ordinal));
        foreach (var (key, types) in expected)
        {
            Assert.Equal(types, actual[key]);
        }
    }

    [Fact]
    public void DocumentNamesNoRemovedBootstrapPrincipal()
    {
        var text = TargetOpenApiDocument.ReadText();

        Assert.DoesNotContain("BootstrapPrincipal", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("local-development", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Development-only", text, StringComparison.Ordinal);
    }

    [Fact]
    public void CatalogUnavailableProblemDocumentsTheCatalogStates()
    {
        using var document = TargetOpenApiDocument.Load();
        var states = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("CatalogUnavailableState")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(static state => state.GetString()!)
            .ToArray();

        Assert.Equal(["absent", "incompatible", "not_ready"], states);
        Assert.Equal(
            "string",
            document.RootElement
                .GetProperty("components")
                .GetProperty("schemas")
                .GetProperty("CatalogUnavailableState")
                .GetProperty("type")
                .GetString());
        Assert.Contains("catalogState", TargetOpenApiDocument.CatalogUnavailableProblemProperties());
        Assert.Contains("traceId", TargetOpenApiDocument.CatalogUnavailableProblemProperties());
    }
}

internal static class TargetOpenApiDocument
{
    private static readonly string DocumentPath = Path.Combine(
        AppContext.BaseDirectory,
        "OpenApi",
        "grimoire-target.json");

    public static string ReadText()
    {
        return File.ReadAllText(DocumentPath);
    }

    public static JsonDocument Load()
    {
        return JsonDocument.Parse(ReadText());
    }

    public static IReadOnlySet<string> CatalogUnavailableProblemProperties()
    {
        return SchemaProperties("CatalogUnavailableProblemDetails").Properties;
    }

    /// <summary>
    /// Asserts that a runtime response body conforms to the schema the document
    /// declares for that operation and status: every required member is present and
    /// no undeclared member appears.
    /// </summary>
    public static void AssertConformsToResponse(
        string documentedPath,
        int status,
        string contentType,
        JsonElement body,
        string method = "get")
    {
        using var document = Load();
        var reference = document.RootElement
            .GetProperty("paths")
            .GetProperty(documentedPath)
            .GetProperty(method)
            .GetProperty("responses")
            .GetProperty(status.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .GetProperty("content")
            .GetProperty(contentType)
            .GetProperty("schema")
            .GetProperty("$ref")
            .GetString()!;
        var schema = SchemaProperties(reference["#/components/schemas/".Length..]);
        var actual = body
            .EnumerateObject()
            .Select(static property => property.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Subset(schema.Properties.ToHashSet(StringComparer.Ordinal), actual);
        Assert.Superset(schema.Required.ToHashSet(StringComparer.Ordinal), actual);
    }

    private static (IReadOnlySet<string> Properties, IReadOnlySet<string> Required) SchemaProperties(
        string schemaName)
    {
        using var document = Load();
        var schema = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty(schemaName);
        var properties = schema
            .GetProperty("properties")
            .EnumerateObject()
            .Select(static property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
        var required = schema.TryGetProperty("required", out var requiredElement)
            ? requiredElement
                .EnumerateArray()
                .Select(static name => name.GetString()!)
                .ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        return (properties, required);
    }
}
