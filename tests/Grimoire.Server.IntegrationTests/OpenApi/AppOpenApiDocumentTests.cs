using System.Text.Json;
using Grimoire.Server.IntegrationTests.OpenApi.Areas;

namespace Grimoire.Server.IntegrationTests.OpenApi;

/// <summary>
/// Asserts the checked-in target OpenAPI document. The server build regenerates the
/// document and fails on any byte difference, so these assertions describe the
/// document the running application produces. Each area's paths, tag, problem types, and
/// operation rules live in its own file under <c>Areas/</c>.
/// </summary>
public sealed class AppOpenApiDocumentTests
{
    [Fact]
    public void DocumentIsOpenApi31WithoutServersOrMachineValues()
    {
        using var document = AppOpenApiDocument.Load();
        var root = document.RootElement;
        var text = AppOpenApiDocument.ReadText();

        Assert.StartsWith("3.1.", root.GetProperty("openapi").GetString(), StringComparison.Ordinal);
        Assert.False(root.TryGetProperty("servers", out _));
        Assert.Contains("/api/v1", root.GetProperty("info").GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("localhost", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/Users/", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentCoversOnlyAccountAdminAnalyticsCatalogCollectionDecksPlaytestsSignInAndHealthOperations()
    {
        using var document = AppOpenApiDocument.Load();
        var paths = document.RootElement
            .GetProperty("paths")
            .EnumerateObject()
            .Select(static path => path.Name)
            .ToArray();

        var failures = AppOpenApiAreaContract.PathFailures(AppOpenApiAreaContract.Discover(), paths);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.DoesNotContain(paths, static path => path.StartsWith("/api/", StringComparison.Ordinal));
        Assert.DoesNotContain(paths, static path => path.Contains("**", StringComparison.Ordinal));

        // The provider's protocol endpoints are not application operations.
        Assert.DoesNotContain(paths, static path =>
            path.StartsWith("/oauth", StringComparison.Ordinal) ||
            path.StartsWith("/openid", StringComparison.Ordinal) ||
            path.StartsWith("/.well-known", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryOperationCarriesItsAreaTag()
    {
        using var document = AppOpenApiDocument.Load();

        var failures = AppOpenApiAreaContract.OperationFailures(
            AppOpenApiAreaContract.Discover(),
            document.RootElement.GetProperty("paths"));
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// The account operations and transport shapes the browser schema is generated from.
    /// Anonymous session status omits the user members, so only four are required:
    /// <c>authenticated</c>, <c>isAdministrator</c>, <c>hasAnalyticsCapability</c>, and
    /// <c>providers</c>.
    /// </summary>
    [Fact]
    public void AccountOperationsDocumentTheBrowserContract()
    {
        using var document = AppOpenApiDocument.Load();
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
        Assert.Equal(
            ["PreviewAccountExternalApproval", "200", "400", "413", "429", "503"],
            Operation("/app-api/account/external-approvals/preview", "post"));
        Assert.Equal(
            ["ConsumeAccountExternalApproval", "200", "400", "409", "413", "503"],
            Operation("/app-api/account/external-approvals/consume", "post"));
        Assert.Equal(
            ["DeleteAccountExternalIdentity", "204", "400", "401", "403", "404", "409", "503"],
            Operation("/app-api/account/external-identities/{id}", "delete"));
        Assert.Equal(["StartExternalSignIn", "302", "303"], Operation("/auth/{slug}", "post"));
        Assert.Equal(["StartExternalLink", "302", "303"], Operation("/auth/{slug}/link", "post"));
        Assert.Equal(["CompleteExternalSignIn", "302", "303"], Operation("/auth/{slug}/complete", "get"));

        // The starts are browser form posts, never JSON.
        foreach (var start in new[] { "/auth/{slug}", "/auth/{slug}/link" })
        {
            Assert.Equal(
                ["application/x-www-form-urlencoded"],
                paths.GetProperty(start).GetProperty("post").GetProperty("requestBody").GetProperty("content")
                    .EnumerateObject().Select(static content => content.Name));
        }

        string[] Required(string schema) =>
            [.. schemas.GetProperty(schema).GetProperty("required").EnumerateArray().Select(static name => name.GetString()!)];

        Assert.Equal(["authenticated", "isAdministrator", "hasAnalyticsCapability", "providers"], Required("AccountSessionStatus"));
        Assert.Equal(
            ["authenticated", "email", "hasAnalyticsCapability", "isAdministrator", "providers", "recentAuthenticationExpiresAt", "userId"],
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
        Assert.Equal(["token"], Required("AccountExternalApprovalToken"));
        Assert.Equal(["label"], Required("AccountExternalApprovalPreview"));
        Assert.Equal(
            ["label"],
            schemas.GetProperty("AccountExternalApprovalPreview").GetProperty("properties").EnumerateObject()
                .Select(static property => property.Name));
        Assert.Equal(["__RequestVerificationToken"], Required("ExternalSignInStartForm"));
        Assert.Equal(
            ["__RequestVerificationToken", "returnUrl"],
            schemas.GetProperty("ExternalSignInStartForm").GetProperty("properties").EnumerateObject()
                .Select(static property => property.Name));
        Assert.Equal(["__RequestVerificationToken"], Required("ExternalLinkStartForm"));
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
        using var document = AppOpenApiDocument.Load();
        var paths = document.RootElement.GetProperty("paths");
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

        var failures = AppOpenApiAreaContract.ProblemTypeFailures(AppOpenApiAreaContract.Discover(), actual);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// The <c>/auth</c> operations are top-level browser navigations: they answer only
    /// redirects, each with a <c>Location</c> header, and every fixed location a refusal or
    /// an outcome can send the browser to is named in <c>x-grimoire-redirect-locations</c>.
    /// </summary>
    [Fact]
    public void ExternalSignInOperationsAnswerOnlyNamedRedirects()
    {
        using var document = AppOpenApiDocument.Load();
        var paths = document.RootElement.GetProperty("paths");

        string[] Locations(string path, string method, string status)
        {
            var response = paths.GetProperty(path).GetProperty(method).GetProperty("responses").GetProperty(status);
            Assert.True(response.GetProperty("headers").TryGetProperty("Location", out _), $"{method} {path} {status} has no Location header.");
            Assert.False(response.TryGetProperty("content", out _), $"{method} {path} {status} has a body.");
            return response.TryGetProperty("x-grimoire-redirect-locations", out var locations)
                ? [.. locations.EnumerateArray().Select(static location => location.GetString()!)]
                : [];
        }

        Assert.Empty(Locations("/auth/{slug}", "post", "302"));
        Assert.Equal(
            [
                "/users/log-in?reason=external-failed",
                "/users/log-in?reason=external-rate-limited",
                "/users/log-in?reason=external-unavailable",
                "/users/log-in?reason=external-failed&continue=authorize",
                "/users/log-in?reason=external-rate-limited&continue=authorize",
                "/users/log-in?reason=external-unavailable&continue=authorize"
            ],
            Locations("/auth/{slug}", "post", "303"));
        Assert.Empty(Locations("/auth/{slug}/link", "post", "302"));
        Assert.Equal(
            [
                "/users/settings?reason=external-link-failed",
                "/users/settings?reason=external-rate-limited",
                "/users/log-in?reason=sign-in-required&returnUrl=/users/settings",
                "/users/log-in?reason=reauthentication-required&returnUrl=/users/settings"
            ],
            Locations("/auth/{slug}/link", "post", "303"));
        Assert.Equal(
            [
                "{returnUrl}",
                "/users/log-in?reason=external-failed",
                "/users/log-in?reason=external-approval-sent",
                "/users/log-in?reason=external-email-missing",
                "/users/log-in?reason=external-email-unverified",
                "/users/log-in?reason=external-failed&continue=authorize",
                "/users/log-in?reason=external-approval-sent&continue=authorize",
                "/users/log-in?reason=external-email-missing&continue=authorize",
                "/users/log-in?reason=external-email-unverified&continue=authorize",
                "/users/settings?reason=external-linked",
                "/users/settings?reason=external-already-linked",
                "/users/settings?reason=external-identity-taken",
                "/users/settings?reason=external-link-failed"
            ],
            Locations("/auth/{slug}/complete", "get", "302"));
        Assert.Equal(["/users/log-in?reason=external-unavailable"], Locations("/auth/{slug}/complete", "get", "303"));
    }

    [Fact]
    public void DocumentNamesNoRemovedBootstrapPrincipal()
    {
        var text = AppOpenApiDocument.ReadText();

        Assert.DoesNotContain("BootstrapPrincipal", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("local-development", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Development-only", text, StringComparison.Ordinal);
    }

    [Fact]
    public void CatalogUnavailableProblemDocumentsTheCatalogStates()
    {
        using var document = AppOpenApiDocument.Load();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var token = schemas.GetProperty("CatalogUnavailableStateToken");

        // A non-nullable string enum: every value a string token, never null.
        Assert.Equal("string", token.GetProperty("type").GetString());
        Assert.Equal(
            ["absent", "incompatible", "not_ready"],
            token.GetProperty("enum").EnumerateArray().Select(static state => state.GetString()));

        // Optional, because the identity-unavailable 503 omits it, but never null when present.
        var problem = schemas.GetProperty("CatalogUnavailableProblem");
        Assert.Equal(
            "#/components/schemas/CatalogUnavailableStateToken",
            problem.GetProperty("properties").GetProperty("catalogState").GetProperty("$ref").GetString());
        Assert.DoesNotContain(
            "catalogState",
            problem.GetProperty("required").EnumerateArray().Select(static name => name.GetString()));
        var properties = AppOpenApiDocument.CatalogUnavailableProblemProperties();
        Assert.Contains("catalogState", properties);
        Assert.Contains("catalogReason", properties);
        Assert.Contains("traceId", properties);
    }

    /// <summary>
    /// The rules support <c>503</c> is one schema for its three problem types: the catalog
    /// members and the rules support <c>reason</c> are all optional, so the catalog-unavailable,
    /// rules-support-unavailable, and identity-unavailable bodies each conform, and
    /// <c>reason</c> names the four-value enum component.
    /// </summary>
    [Fact]
    public void RulesSupportUnavailableProblemDocumentsItsReasons()
    {
        using var document = AppOpenApiDocument.Load();
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var reason = schemas.GetProperty("CatalogRulesSupportUnavailableReason");
        var problem = schemas.GetProperty("CatalogRulesSupportUnavailableProblem");
        var properties = problem.GetProperty("properties");

        Assert.Equal("string", reason.GetProperty("type").GetString());
        Assert.Equal(
            ["manifest_missing", "manifest_malformed", "manifest_version_mismatch", "snapshot_failed"],
            reason.GetProperty("enum").EnumerateArray().Select(static value => value.GetString()));
        Assert.Equal("#/components/schemas/CatalogRulesSupportUnavailableReason", properties.GetProperty("reason").GetProperty("$ref").GetString());
        Assert.Equal("#/components/schemas/CatalogUnavailableStateToken", properties.GetProperty("catalogState").GetProperty("$ref").GetString());
        Assert.Contains("catalogReason", properties.EnumerateObject().Select(static property => property.Name));
        Assert.Equal(
            ["type", "title", "status", "instance", "traceId"],
            problem.GetProperty("required").EnumerateArray().Select(static name => name.GetString()));

        string[] bodies =
        [
            """{"type":"urn:grimoire:problem:catalog-unavailable","title":"t","status":503,"instance":"urn:grimoire:problem:app-api","traceId":"x","catalogState":"not_ready","catalogReason":"catalog_import_not_ready"}""",
            """{"type":"urn:grimoire:problem:rules-support-unavailable","title":"t","status":503,"instance":"urn:grimoire:problem:app-api","traceId":"x","reason":"snapshot_failed"}""",
            """{"type":"urn:grimoire:problem:identity-unavailable","title":"t","status":503,"instance":"urn:grimoire:problem:app-api","traceId":"x"}""",
        ];
        foreach (var path in new[] { "/app-api/catalog/mtg/cards/{id}/rules-support", "/app-api/catalog/mtg/rules-support/formats" })
        {
            foreach (var body in bodies)
            {
                using var parsed = JsonDocument.Parse(body);
                AppOpenApiDocument.AssertConformsDeeply(path, 503, "application/problem+json", parsed.RootElement);
            }
        }
    }

    /// <summary>
    /// The administrator browser contract the frontend generates its schema from: each operation's
    /// statuses and bodies, the camelCase job summary without the computed members, the
    /// optional <c>force</c>, and the <c>job</c> extension of the <c>409</c>.
    /// </summary>
    [Fact]
    public void AdminOperationsDocumentTheBrowserContract()
    {
        using var document = AppOpenApiDocument.Load();
        var paths = document.RootElement.GetProperty("paths");
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        foreach (var (path, method, operationId, statuses) in AdminOpenApiExpectations.BrowserOperations)
        {
            var operation = paths.GetProperty(path).GetProperty(method);
            Assert.Equal(operationId, operation.GetProperty("operationId").GetString());
            Assert.Equal(statuses, operation.GetProperty("responses").EnumerateObject().Select(static response => response.Name));
        }

        string ResponseRef(string path, string method, string status) =>
            OpenApiConformance.ResponseSchema(
                    document.RootElement,
                    path,
                    int.Parse(status, System.Globalization.CultureInfo.InvariantCulture),
                    status.StartsWith('2') ? "application/json" : "application/problem+json",
                    method)
                .GetProperty("$ref").GetString()!;

        Assert.Equal("#/components/schemas/AdminConsole", ResponseRef("/app-api/admin/operations/console", "post", "200"));
        Assert.Equal("#/components/schemas/AdminCatalogJobSummary", ResponseRef("/app-api/admin/operations/jobs/{id}", "get", "200"));
        Assert.Equal("#/components/schemas/AdminCatalogJobSummary", ResponseRef("/app-api/admin/catalog/mtg/import", "post", "202"));
        Assert.Equal("#/components/schemas/AdminCatalogJobSummary", ResponseRef("/app-api/admin/catalog/mtg/pricing-refresh", "post", "202"));
        foreach (var action in new[] { "retry", "cancel" })
        {
            var path = $"/app-api/admin/operations/jobs/{{id}}/{action}";
            Assert.Equal("#/components/schemas/AdminCatalogJobSummary", ResponseRef(path, "post", "200"));
            Assert.Equal("#/components/schemas/AdminJobIneligibleProblem", ResponseRef(path, "post", "409"));
        }

        string[] Required(string schema) =>
            [.. schemas.GetProperty(schema).GetProperty("required").EnumerateArray().Select(static name => name.GetString()!)];
        string[] Properties(string schema) =>
            [.. schemas.GetProperty(schema).GetProperty("properties").EnumerateObject().Select(static property => property.Name)];

        Assert.Equal(["source"], Required("AdminCatalogImportRequest"));
        Assert.Equal(["source", "force", "fromFile", "setsFromFile"], Properties("AdminCatalogImportRequest"));
        Assert.False(
            schemas.GetProperty("AdminCatalogImportRequest").GetProperty("properties").GetProperty("force").GetProperty("default").GetBoolean());
        Assert.Equal(
            ["seed", "snapshot"],
            schemas.GetProperty("AdminCatalogImportSource").GetProperty("enum").EnumerateArray().Select(static value => value.GetString()));
        Assert.Equal(
            ["card_data", "pricing"],
            schemas.GetProperty("AdminCatalogJobDomain").GetProperty("enum").EnumerateArray().Select(static value => value.GetString()));

        var summary = Properties("AdminCatalogJobSummary");
        Assert.Equal(41, summary.Length);
        Assert.Equal(summary, Required("AdminCatalogJobSummary"));
        foreach (var computed in new[] { "activityAt", "isOpenFailure", "errorSummary" })
        {
            Assert.DoesNotContain(computed, summary);
        }

        Assert.Equal(["type", "title", "status", "instance", "traceId"], Required("AdminJobIneligibleProblem"));
        Assert.Contains("job", Properties("AdminJobIneligibleProblem"));
        Assert.Equal(["refreshHealth", "cardData", "pricing"], Required("AdminConsole"));
        foreach (var section in new[] { "AdminConsoleRefreshHealthSection", "AdminConsoleCardDataSection", "AdminConsolePricingSection" })
        {
            Assert.Equal(["value", "degraded"], Required(section));
        }

        Assert.Equal(["domains"], Required("AdminRefreshHealth"));
        Assert.Equal(["catalogReady", "freshness", "scheduleCron", "latestAttempt", "recentJobs"], Required("AdminPricingSection"));
        Assert.Equal(
            ["snapshotFreshness", "latestSnapshotAttempt", "recentJobs", "snapshotScheduleCron", "signalScheduleCron", "signalEvidence"],
            Required("AdminCardDataSection"));
        Assert.Equal(["recentEvaluations", "degraded"], Required("AdminSignalEvidenceSection"));
    }
}
