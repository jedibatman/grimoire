using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi;

/// <summary>
/// Asserts the checked-in target OpenAPI document. The server build regenerates the
/// document and fails on any byte difference, so these assertions describe the
/// document the running application produces.
/// </summary>
public sealed class AppOpenApiDocumentTests
{
    private static readonly string[] RulesSupportUnavailableTypes =
    [
        "urn:grimoire:problem:catalog-unavailable",
        "urn:grimoire:problem:rules-support-unavailable",
        "urn:grimoire:problem:identity-unavailable",
    ];

    private static readonly string[] ExpectedPaths =
    [
        "/app-api/account/access-requests",
        "/app-api/account/antiforgery",
        "/app-api/account/email-changes",
        "/app-api/account/email-changes/consume",
        "/app-api/account/external-approvals/consume",
        "/app-api/account/external-approvals/preview",
        "/app-api/account/external-identities/{id}",
        "/app-api/account/locale",
        "/app-api/account/magic-links/consume",
        "/app-api/account/password",
        "/app-api/account/password-sessions",
        "/app-api/account/session",
        "/app-api/account/settings",
        "/app-api/admin/analytics/usage",
        "/app-api/admin/catalog/mtg/import",
        "/app-api/admin/catalog/mtg/pricing-refresh",
        "/app-api/admin/operations/console",
        "/app-api/admin/operations/jobs/{id}",
        "/app-api/admin/operations/jobs/{id}/cancel",
        "/app-api/admin/operations/jobs/{id}/retry",
        "/app-api/admin/product-access/lookup",
        "/app-api/admin/product-access/users/{userId}",
        "/app-api/analytics/dashboard",
        "/app-api/analytics/events",
        "/app-api/catalog/mtg/cards",
        "/app-api/catalog/mtg/cards/{id}",
        "/app-api/catalog/mtg/cards/{id}/prints",
        "/app-api/catalog/mtg/cards/{id}/rules-support",
        "/app-api/catalog/mtg/filter-options",
        "/app-api/catalog/mtg/prints/{id}",
        "/app-api/catalog/mtg/rules-support/formats",
        "/app-api/catalog/mtg/rules-support/formats/{format}",
        "/app-api/catalog/mtg/rules-support/formats/{format}/cards",
        "/app-api/collection/cards",
        "/app-api/collection/cards/{id}",
        "/app-api/collection/import/apply",
        "/app-api/collection/import/preview",
        "/app-api/decks",
        "/app-api/decks/{id}",
        "/app-api/decks/{id}/commanders",
        "/app-api/decks/{id}/commanders/{commanderId}",
        "/app-api/decks/{id}/entries",
        "/app-api/decks/{id}/entries/{entryId}",
        "/app-api/decks/{id}/import/apply",
        "/app-api/decks/{id}/import/preview",
        "/app-api/decks/{id}/import/preview-file",
        "/app-api/playtests/decks/{deckId}",
        "/app-api/playtests/decks/{deckId}/readiness",
        "/app-api/playtests/decks/{deckId}/sessions",
        "/app-api/playtests/sessions/{sessionId}",
        "/app-api/playtests/sessions/{sessionId}/actions",
        "/app-api/playtests/sessions/{sessionId}/advance",
        "/app-api/rules/mtg/mechanics",
        "/app-api/rules/mtg/mechanics/{id}",
        "/auth/{slug}",
        "/auth/{slug}/complete",
        "/auth/{slug}/link",
        "/health/live",
        "/health/ready"
    ];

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

        Assert.Equal(ExpectedPaths, paths);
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

        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject())
            {
                var tags = operation.Value
                    .GetProperty("tags")
                    .EnumerateArray()
                    .Select(static tag => tag.GetString()!)
                    .ToArray();

                if (path.Name.StartsWith("/app-api/catalog/", StringComparison.Ordinal))
                {
                    Assert.Equal(["Catalog"], tags);
                    Assert.False(operation.Value.TryGetProperty("security", out _), $"{path.Name} is session-only.");
                }
                else if (path.Name.StartsWith("/app-api/collection/", StringComparison.Ordinal))
                {
                    Assert.Equal(["Collection"], tags);
                    Assert.False(operation.Value.TryGetProperty("security", out _), $"{path.Name} is session-only.");
                    Assert.Contains("503", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                }
                else if (path.Name.StartsWith("/app-api/decks", StringComparison.Ordinal))
                {
                    Assert.Equal(["Decks"], tags);
                    Assert.False(operation.Value.TryGetProperty("security", out _), $"{path.Name} is session-only.");
                    Assert.Contains("503", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                }
                else if (path.Name.StartsWith("/app-api/playtests/", StringComparison.Ordinal))
                {
                    Assert.Equal(["Playtests"], tags);
                    Assert.False(operation.Value.TryGetProperty("security", out _), $"{path.Name} is session-only.");
                    Assert.Contains("503", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                }
                else if (path.Name.StartsWith("/app-api/rules/", StringComparison.Ordinal))
                {
                    // The mechanic glossary carries the Playtests tag.
                    Assert.Equal(["Playtests"], tags);
                    Assert.False(operation.Value.TryGetProperty("security", out _), $"{path.Name} is session-only.");
                    Assert.Contains("503", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                }
                else if (path.Name.StartsWith("/app-api/analytics/", StringComparison.Ordinal))
                {
                    Assert.Equal(["Analytics"], tags);
                    Assert.False(operation.Value.TryGetProperty("security", out _), $"{path.Name} is session-only.");
                    Assert.Contains("503", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                }
                else if (path.Name.StartsWith("/app-api/admin/", StringComparison.Ordinal))
                {
                    Assert.Equal(["Admin"], tags);
                    Assert.False(operation.Value.TryGetProperty("security", out _), $"{path.Name} is session-only.");
                    Assert.Equal(
                        ["401", "403", "503"],
                        operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name)
                            .Where(static status => status is "401" or "403" or "503"));
                }
                else if (path.Name.StartsWith("/app-api/account/", StringComparison.Ordinal))
                {
                    Assert.Equal(["Account"], tags);
                    Assert.Contains("503", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                }
                else if (path.Name.StartsWith("/auth/", StringComparison.Ordinal))
                {
                    Assert.Equal(["ExternalSignIn"], tags);
                    Assert.Equal(
                        ["302", "303"],
                        operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                }
                else
                {
                    Assert.Equal(["Health"], tags);
                }
            }
        }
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
            ["post /app-api/account/external-approvals/preview 400"] =
                ["urn:grimoire:problem:invalid-link", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/account/external-approvals/preview 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/account/external-approvals/preview 429"] = ["urn:grimoire:problem:rate-limited"],
            ["post /app-api/account/external-approvals/preview 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/account/external-approvals/consume 400"] =
                ["urn:grimoire:problem:invalid-link", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/account/external-approvals/consume 409"] = ["urn:grimoire:problem:external-identity-unavailable"],
            ["post /app-api/account/external-approvals/consume 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/account/external-approvals/consume 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["delete /app-api/account/external-identities/{id} 400"] = ["urn:grimoire:problem:antiforgery"],
            ["delete /app-api/account/external-identities/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["delete /app-api/account/external-identities/{id} 403"] = ["urn:grimoire:problem:reauthentication-required"],
            ["delete /app-api/account/external-identities/{id} 404"] = ["urn:grimoire:problem:external-identity-not-found"],
            ["delete /app-api/account/external-identities/{id} 409"] =
                ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:last-sign-in-method"],
            ["delete /app-api/account/external-identities/{id} 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/admin/analytics/usage 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/admin/analytics/usage 403"] = ["urn:grimoire:problem:forbidden"],
            ["get /app-api/admin/analytics/usage 503"] = ["urn:grimoire:problem:analytics-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/admin/catalog/mtg/import 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/admin/catalog/mtg/import 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/admin/catalog/mtg/import 403"] = ["urn:grimoire:problem:forbidden"],
            ["post /app-api/admin/catalog/mtg/import 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/admin/catalog/mtg/import 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/admin/catalog/mtg/import 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/admin/catalog/mtg/pricing-refresh 400"] = ["urn:grimoire:problem:antiforgery"],
            ["post /app-api/admin/catalog/mtg/pricing-refresh 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/admin/catalog/mtg/pricing-refresh 403"] = ["urn:grimoire:problem:forbidden"],
            ["post /app-api/admin/catalog/mtg/pricing-refresh 409"] = ["urn:grimoire:problem:catalog-not-ready", "urn:grimoire:problem:principal-changed"],
            ["post /app-api/admin/catalog/mtg/pricing-refresh 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/admin/operations/console 400"] = ["urn:grimoire:problem:antiforgery"],
            ["post /app-api/admin/operations/console 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/admin/operations/console 403"] = ["urn:grimoire:problem:forbidden"],
            ["post /app-api/admin/operations/console 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/admin/operations/console 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/admin/operations/jobs/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/admin/operations/jobs/{id} 403"] = ["urn:grimoire:problem:forbidden"],
            ["get /app-api/admin/operations/jobs/{id} 404"] = ["urn:grimoire:problem:job-not-found"],
            ["get /app-api/admin/operations/jobs/{id} 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/admin/operations/jobs/{id}/cancel 400"] = ["urn:grimoire:problem:antiforgery"],
            ["post /app-api/admin/operations/jobs/{id}/cancel 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/admin/operations/jobs/{id}/cancel 403"] = ["urn:grimoire:problem:forbidden"],
            ["post /app-api/admin/operations/jobs/{id}/cancel 404"] = ["urn:grimoire:problem:job-not-found"],
            ["post /app-api/admin/operations/jobs/{id}/cancel 409"] = ["urn:grimoire:problem:job-ineligible", "urn:grimoire:problem:principal-changed"],
            ["post /app-api/admin/operations/jobs/{id}/cancel 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/admin/operations/jobs/{id}/retry 400"] = ["urn:grimoire:problem:antiforgery"],
            ["post /app-api/admin/operations/jobs/{id}/retry 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/admin/operations/jobs/{id}/retry 403"] = ["urn:grimoire:problem:forbidden"],
            ["post /app-api/admin/operations/jobs/{id}/retry 404"] = ["urn:grimoire:problem:job-not-found"],
            ["post /app-api/admin/operations/jobs/{id}/retry 409"] = ["urn:grimoire:problem:job-ineligible", "urn:grimoire:problem:principal-changed"],
            ["post /app-api/admin/operations/jobs/{id}/retry 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/admin/product-access/lookup 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/admin/product-access/lookup 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/admin/product-access/lookup 403"] = ["urn:grimoire:problem:forbidden"],
            ["post /app-api/admin/product-access/lookup 404"] = ["urn:grimoire:problem:account-not-found"],
            ["post /app-api/admin/product-access/lookup 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/admin/product-access/lookup 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/admin/product-access/lookup 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["patch /app-api/admin/product-access/users/{userId} 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["patch /app-api/admin/product-access/users/{userId} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["patch /app-api/admin/product-access/users/{userId} 403"] = ["urn:grimoire:problem:forbidden"],
            ["patch /app-api/admin/product-access/users/{userId} 404"] = ["urn:grimoire:problem:account-not-found"],
            ["patch /app-api/admin/product-access/users/{userId} 409"] = ["urn:grimoire:problem:principal-changed"],
            ["patch /app-api/admin/product-access/users/{userId} 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["patch /app-api/admin/product-access/users/{userId} 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/analytics/dashboard 400"] = ["urn:grimoire:problem:antiforgery"],
            ["post /app-api/analytics/dashboard 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/analytics/dashboard 403"] = ["urn:grimoire:problem:forbidden"],
            ["post /app-api/analytics/dashboard 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/analytics/dashboard 503"] = ["urn:grimoire:problem:analytics-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/analytics/events 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/analytics/events 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/analytics/events 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/analytics/events 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/analytics/events 503"] = ["urn:grimoire:problem:analytics-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/catalog/mtg/cards 400"] = ["urn:grimoire:problem:validation"],
            ["get /app-api/catalog/mtg/cards 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/catalog/mtg/cards 503"] =
                ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/catalog/mtg/cards/{id} 400"] = ["urn:grimoire:problem:validation"],
            ["get /app-api/catalog/mtg/cards/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/catalog/mtg/cards/{id} 404"] = ["urn:grimoire:problem:catalog-card-not-found"],
            ["get /app-api/catalog/mtg/cards/{id} 503"] =
                ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/catalog/mtg/cards/{id}/prints 400"] = ["urn:grimoire:problem:validation"],
            ["get /app-api/catalog/mtg/cards/{id}/prints 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/catalog/mtg/cards/{id}/prints 404"] = ["urn:grimoire:problem:catalog-card-not-found"],
            ["get /app-api/catalog/mtg/cards/{id}/prints 503"] =
                ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/catalog/mtg/filter-options 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/catalog/mtg/filter-options 503"] =
                ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/catalog/mtg/prints/{id} 400"] = ["urn:grimoire:problem:validation"],
            ["get /app-api/catalog/mtg/prints/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/catalog/mtg/prints/{id} 404"] = ["urn:grimoire:problem:catalog-print-not-found"],
            ["get /app-api/catalog/mtg/prints/{id} 503"] =
                ["urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/catalog/mtg/cards/{id}/rules-support 400"] = ["urn:grimoire:problem:validation"],
            ["get /app-api/catalog/mtg/cards/{id}/rules-support 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/catalog/mtg/cards/{id}/rules-support 404"] = ["urn:grimoire:problem:catalog-card-not-found"],
            ["get /app-api/catalog/mtg/cards/{id}/rules-support 503"] = RulesSupportUnavailableTypes,
            ["get /app-api/catalog/mtg/rules-support/formats 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/catalog/mtg/rules-support/formats 503"] = RulesSupportUnavailableTypes,
            ["get /app-api/catalog/mtg/rules-support/formats/{format} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/catalog/mtg/rules-support/formats/{format} 404"] = ["urn:grimoire:problem:catalog-format-not-found"],
            ["get /app-api/catalog/mtg/rules-support/formats/{format} 503"] = RulesSupportUnavailableTypes,
            ["get /app-api/catalog/mtg/rules-support/formats/{format}/cards 400"] = ["urn:grimoire:problem:validation"],
            ["get /app-api/catalog/mtg/rules-support/formats/{format}/cards 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/catalog/mtg/rules-support/formats/{format}/cards 404"] = ["urn:grimoire:problem:catalog-format-not-found"],
            ["get /app-api/catalog/mtg/rules-support/formats/{format}/cards 503"] = RulesSupportUnavailableTypes,
            ["get /app-api/collection/cards 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/collection/cards 503"] = ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/collection/cards 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/collection/cards 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/collection/cards 404"] = ["urn:grimoire:problem:collection-card-not-found"],
            ["post /app-api/collection/cards 409"] = ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"],
            ["post /app-api/collection/cards 503"] = ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/collection/cards/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/collection/cards/{id} 404"] = ["urn:grimoire:problem:collection-card-not-found"],
            ["get /app-api/collection/cards/{id} 503"] = ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["patch /app-api/collection/cards/{id} 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["patch /app-api/collection/cards/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["patch /app-api/collection/cards/{id} 404"] = ["urn:grimoire:problem:collection-card-not-found"],
            ["patch /app-api/collection/cards/{id} 409"] = ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"],
            ["patch /app-api/collection/cards/{id} 503"] = ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["delete /app-api/collection/cards/{id} 400"] = ["urn:grimoire:problem:antiforgery"],
            ["delete /app-api/collection/cards/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["delete /app-api/collection/cards/{id} 404"] = ["urn:grimoire:problem:collection-card-not-found"],
            ["delete /app-api/collection/cards/{id} 409"] = ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"],
            ["delete /app-api/collection/cards/{id} 503"] = ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/collection/import/preview 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/collection/import/preview 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/collection/import/preview 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/collection/import/preview 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/collection/import/preview 503"] = ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/collection/import/apply 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/collection/import/apply 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/collection/import/apply 409"] = ["urn:grimoire:problem:collection-import-stale", "urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"],
            ["post /app-api/collection/import/apply 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/collection/import/apply 422"] = ["urn:grimoire:problem:collection-import-incomplete"],
            ["post /app-api/collection/import/apply 503"] = ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/decks 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/decks 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/decks 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/decks 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/decks 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict", "urn:grimoire:problem:deck-import-stale"],
            ["post /app-api/decks 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/decks 422"] = ["urn:grimoire:problem:deck-import-incomplete"],
            ["post /app-api/decks 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/decks/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/decks/{id} 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["get /app-api/decks/{id} 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["patch /app-api/decks/{id} 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["patch /app-api/decks/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["patch /app-api/decks/{id} 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["patch /app-api/decks/{id} 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"],
            ["patch /app-api/decks/{id} 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["patch /app-api/decks/{id} 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["delete /app-api/decks/{id} 400"] = ["urn:grimoire:problem:antiforgery"],
            ["delete /app-api/decks/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["delete /app-api/decks/{id} 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["delete /app-api/decks/{id} 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"],
            ["delete /app-api/decks/{id} 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/decks/{id}/commanders 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/decks/{id}/commanders 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/decks/{id}/commanders 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["post /app-api/decks/{id}/commanders 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"],
            ["post /app-api/decks/{id}/commanders 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/decks/{id}/commanders 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["delete /app-api/decks/{id}/commanders/{commanderId} 400"] = ["urn:grimoire:problem:antiforgery"],
            ["delete /app-api/decks/{id}/commanders/{commanderId} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["delete /app-api/decks/{id}/commanders/{commanderId} 404"] = ["urn:grimoire:problem:deck-not-found", "urn:grimoire:problem:deck-item-not-found"],
            ["delete /app-api/decks/{id}/commanders/{commanderId} 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"],
            ["delete /app-api/decks/{id}/commanders/{commanderId} 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["put /app-api/decks/{id}/entries 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["put /app-api/decks/{id}/entries 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["put /app-api/decks/{id}/entries 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["put /app-api/decks/{id}/entries 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"],
            ["put /app-api/decks/{id}/entries 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["put /app-api/decks/{id}/entries 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["patch /app-api/decks/{id}/entries/{entryId} 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["patch /app-api/decks/{id}/entries/{entryId} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["patch /app-api/decks/{id}/entries/{entryId} 404"] = ["urn:grimoire:problem:deck-not-found", "urn:grimoire:problem:deck-item-not-found"],
            ["patch /app-api/decks/{id}/entries/{entryId} 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"],
            ["patch /app-api/decks/{id}/entries/{entryId} 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["patch /app-api/decks/{id}/entries/{entryId} 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["delete /app-api/decks/{id}/entries/{entryId} 400"] = ["urn:grimoire:problem:antiforgery"],
            ["delete /app-api/decks/{id}/entries/{entryId} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["delete /app-api/decks/{id}/entries/{entryId} 404"] = ["urn:grimoire:problem:deck-not-found", "urn:grimoire:problem:deck-item-not-found"],
            ["delete /app-api/decks/{id}/entries/{entryId} 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-conflict"],
            ["delete /app-api/decks/{id}/entries/{entryId} 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/decks/{id}/import/apply 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/decks/{id}/import/apply 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/decks/{id}/import/apply 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["post /app-api/decks/{id}/import/apply 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:deck-import-stale"],
            ["post /app-api/decks/{id}/import/apply 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/decks/{id}/import/apply 422"] = ["urn:grimoire:problem:deck-import-incomplete"],
            ["post /app-api/decks/{id}/import/apply 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/decks/{id}/import/preview 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/decks/{id}/import/preview 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/decks/{id}/import/preview 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["post /app-api/decks/{id}/import/preview 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/decks/{id}/import/preview 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/decks/{id}/import/preview 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/decks/{id}/import/preview-file 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/decks/{id}/import/preview-file 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/decks/{id}/import/preview-file 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["post /app-api/decks/{id}/import/preview-file 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/decks/{id}/import/preview-file 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/decks/{id}/import/preview-file 503"] = ["urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/playtests/decks/{deckId} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/playtests/decks/{deckId} 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["get /app-api/playtests/decks/{deckId} 503"] = ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable", "urn:grimoire:problem:decks-unavailable"],
            ["post /app-api/playtests/decks/{deckId}/readiness 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/playtests/decks/{deckId}/readiness 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/playtests/decks/{deckId}/readiness 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["post /app-api/playtests/decks/{deckId}/readiness 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/playtests/decks/{deckId}/readiness 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/playtests/decks/{deckId}/readiness 503"] = ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable", "urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:catalog-unavailable"],
            ["post /app-api/playtests/decks/{deckId}/sessions 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/playtests/decks/{deckId}/sessions 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/playtests/decks/{deckId}/sessions 404"] = ["urn:grimoire:problem:deck-not-found"],
            ["post /app-api/playtests/decks/{deckId}/sessions 409"] = ["urn:grimoire:problem:principal-changed"],
            ["post /app-api/playtests/decks/{deckId}/sessions 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/playtests/decks/{deckId}/sessions 422"] = ["urn:grimoire:problem:playtest-not-ready"],
            ["post /app-api/playtests/decks/{deckId}/sessions 503"] = ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable", "urn:grimoire:problem:decks-unavailable", "urn:grimoire:problem:catalog-unavailable", "urn:grimoire:problem:playtest-capacity"],
            ["get /app-api/playtests/sessions/{sessionId} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/playtests/sessions/{sessionId} 404"] = ["urn:grimoire:problem:playtest-session-not-found"],
            ["get /app-api/playtests/sessions/{sessionId} 503"] = ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["delete /app-api/playtests/sessions/{sessionId} 400"] = ["urn:grimoire:problem:antiforgery"],
            ["delete /app-api/playtests/sessions/{sessionId} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["delete /app-api/playtests/sessions/{sessionId} 404"] = ["urn:grimoire:problem:playtest-session-not-found"],
            ["delete /app-api/playtests/sessions/{sessionId} 409"] = ["urn:grimoire:problem:principal-changed"],
            ["delete /app-api/playtests/sessions/{sessionId} 503"] = ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable"],
            ["post /app-api/playtests/sessions/{sessionId}/actions 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/playtests/sessions/{sessionId}/actions 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/playtests/sessions/{sessionId}/actions 404"] = ["urn:grimoire:problem:playtest-session-not-found"],
            ["post /app-api/playtests/sessions/{sessionId}/actions 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:playtest-stale", "urn:grimoire:problem:playtest-state-conflict", "urn:grimoire:problem:playtest-command-reused"],
            ["post /app-api/playtests/sessions/{sessionId}/actions 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/playtests/sessions/{sessionId}/actions 422"] = ["urn:grimoire:problem:playtest-action-rejected"],
            ["post /app-api/playtests/sessions/{sessionId}/actions 503"] = ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable", "urn:grimoire:problem:decks-unavailable"],
            ["post /app-api/playtests/sessions/{sessionId}/advance 400"] = ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"],
            ["post /app-api/playtests/sessions/{sessionId}/advance 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["post /app-api/playtests/sessions/{sessionId}/advance 404"] = ["urn:grimoire:problem:playtest-session-not-found"],
            ["post /app-api/playtests/sessions/{sessionId}/advance 409"] = ["urn:grimoire:problem:principal-changed", "urn:grimoire:problem:playtest-stale", "urn:grimoire:problem:playtest-state-conflict", "urn:grimoire:problem:playtest-command-reused"],
            ["post /app-api/playtests/sessions/{sessionId}/advance 413"] = ["urn:grimoire:problem:payload-too-large"],
            ["post /app-api/playtests/sessions/{sessionId}/advance 422"] = ["urn:grimoire:problem:playtest-action-rejected"],
            ["post /app-api/playtests/sessions/{sessionId}/advance 503"] = ["urn:grimoire:problem:playtest-unavailable", "urn:grimoire:problem:identity-unavailable", "urn:grimoire:problem:decks-unavailable"],
            ["get /app-api/rules/mtg/mechanics 400"] = ["urn:grimoire:problem:validation"],
            ["get /app-api/rules/mtg/mechanics 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/rules/mtg/mechanics 503"] = ["urn:grimoire:problem:identity-unavailable"],
            ["get /app-api/rules/mtg/mechanics/{id} 401"] = ["urn:grimoire:problem:unauthenticated"],
            ["get /app-api/rules/mtg/mechanics/{id} 404"] = ["urn:grimoire:problem:mechanic-not-found"],
            ["get /app-api/rules/mtg/mechanics/{id} 503"] = ["urn:grimoire:problem:identity-unavailable"]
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
        var expected = new (string Path, string Method, string OperationId, string[] Statuses)[]
        {
            ("/app-api/admin/operations/console", "post", "LoadAdminConsole", ["200", "400", "401", "403", "409", "503"]),
            ("/app-api/admin/operations/jobs/{id}", "get", "GetAdminJob", ["200", "401", "403", "404", "503"]),
            ("/app-api/admin/catalog/mtg/import", "post", "ImportAdminCatalog", ["202", "400", "401", "403", "409", "413", "503"]),
            ("/app-api/admin/catalog/mtg/pricing-refresh", "post", "RefreshAdminPricing", ["202", "400", "401", "403", "409", "503"]),
            ("/app-api/admin/operations/jobs/{id}/retry", "post", "RetryAdminJob", ["200", "400", "401", "403", "404", "409", "503"]),
            ("/app-api/admin/operations/jobs/{id}/cancel", "post", "CancelAdminJob", ["200", "400", "401", "403", "404", "409", "503"])
        };

        foreach (var (path, method, operationId, statuses) in expected)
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
