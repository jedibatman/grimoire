using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>The administrator console, catalog jobs, product access, and usage.</summary>
internal sealed class AdminOpenApiExpectations : IAppOpenApiAreaExpectations
{
    /// <summary>
    /// The administrator operations the browser calls: each one's operation id and statuses.
    /// </summary>
    public static IReadOnlyList<(string Path, string Method, string OperationId, string[] Statuses)> BrowserOperations { get; } =
    [
        ("/app-api/admin/operations/console", "post", "LoadAdminConsole", ["200", "400", "401", "403", "409", "503"]),
        ("/app-api/admin/operations/jobs/{id}", "get", "GetAdminJob", ["200", "401", "403", "404", "503"]),
        ("/app-api/admin/catalog/mtg/import", "post", "ImportAdminCatalog", ["202", "400", "401", "403", "409", "413", "503"]),
        ("/app-api/admin/catalog/mtg/pricing-refresh", "post", "RefreshAdminPricing", ["202", "400", "401", "403", "409", "503"]),
        ("/app-api/admin/operations/jobs/{id}/retry", "post", "RetryAdminJob", ["200", "400", "401", "403", "404", "409", "503"]),
        ("/app-api/admin/operations/jobs/{id}/cancel", "post", "CancelAdminJob", ["200", "400", "401", "403", "404", "409", "503"]),
    ];

    public string Area => "admin";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/app-api/admin"];

    public string Tag => "Admin";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/app-api/admin/analytics/usage",
        "/app-api/admin/catalog/mtg/import",
        "/app-api/admin/catalog/mtg/pricing-refresh",
        "/app-api/admin/operations/console",
        "/app-api/admin/operations/jobs/{id}",
        "/app-api/admin/operations/jobs/{id}/cancel",
        "/app-api/admin/operations/jobs/{id}/retry",
        "/app-api/admin/product-access/lookup",
        "/app-api/admin/product-access/users/{userId}",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } =
    [
        ("get /app-api/admin/analytics/usage 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/admin/analytics/usage 403", ["urn:grimoire:problem:forbidden"]),
        ("get /app-api/admin/analytics/usage 503", ["urn:grimoire:problem:analytics-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/admin/catalog/mtg/import 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/admin/catalog/mtg/import 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/admin/catalog/mtg/import 403", ["urn:grimoire:problem:forbidden"]),
        ("post /app-api/admin/catalog/mtg/import 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/admin/catalog/mtg/import 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/admin/catalog/mtg/import 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/admin/catalog/mtg/pricing-refresh 400", ["urn:grimoire:problem:antiforgery"]),
        ("post /app-api/admin/catalog/mtg/pricing-refresh 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/admin/catalog/mtg/pricing-refresh 403", ["urn:grimoire:problem:forbidden"]),
        ("post /app-api/admin/catalog/mtg/pricing-refresh 409", ["urn:grimoire:problem:catalog-not-ready", "urn:grimoire:problem:principal-changed"]),
        ("post /app-api/admin/catalog/mtg/pricing-refresh 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/admin/operations/console 400", ["urn:grimoire:problem:antiforgery"]),
        ("post /app-api/admin/operations/console 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/admin/operations/console 403", ["urn:grimoire:problem:forbidden"]),
        ("post /app-api/admin/operations/console 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/admin/operations/console 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/admin/operations/jobs/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/admin/operations/jobs/{id} 403", ["urn:grimoire:problem:forbidden"]),
        ("get /app-api/admin/operations/jobs/{id} 404", ["urn:grimoire:problem:job-not-found"]),
        ("get /app-api/admin/operations/jobs/{id} 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/admin/operations/jobs/{id}/cancel 400", ["urn:grimoire:problem:antiforgery"]),
        ("post /app-api/admin/operations/jobs/{id}/cancel 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/admin/operations/jobs/{id}/cancel 403", ["urn:grimoire:problem:forbidden"]),
        ("post /app-api/admin/operations/jobs/{id}/cancel 404", ["urn:grimoire:problem:job-not-found"]),
        ("post /app-api/admin/operations/jobs/{id}/cancel 409", ["urn:grimoire:problem:job-ineligible", "urn:grimoire:problem:principal-changed"]),
        ("post /app-api/admin/operations/jobs/{id}/cancel 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/admin/operations/jobs/{id}/retry 400", ["urn:grimoire:problem:antiforgery"]),
        ("post /app-api/admin/operations/jobs/{id}/retry 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/admin/operations/jobs/{id}/retry 403", ["urn:grimoire:problem:forbidden"]),
        ("post /app-api/admin/operations/jobs/{id}/retry 404", ["urn:grimoire:problem:job-not-found"]),
        ("post /app-api/admin/operations/jobs/{id}/retry 409", ["urn:grimoire:problem:job-ineligible", "urn:grimoire:problem:principal-changed"]),
        ("post /app-api/admin/operations/jobs/{id}/retry 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/admin/product-access/lookup 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/admin/product-access/lookup 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/admin/product-access/lookup 403", ["urn:grimoire:problem:forbidden"]),
        ("post /app-api/admin/product-access/lookup 404", ["urn:grimoire:problem:account-not-found"]),
        ("post /app-api/admin/product-access/lookup 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/admin/product-access/lookup 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/admin/product-access/lookup 503", ["urn:grimoire:problem:identity-unavailable"]),
        ("patch /app-api/admin/product-access/users/{userId} 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("patch /app-api/admin/product-access/users/{userId} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("patch /app-api/admin/product-access/users/{userId} 403", ["urn:grimoire:problem:forbidden"]),
        ("patch /app-api/admin/product-access/users/{userId} 404", ["urn:grimoire:problem:account-not-found"]),
        ("patch /app-api/admin/product-access/users/{userId} 409", ["urn:grimoire:problem:principal-changed"]),
        ("patch /app-api/admin/product-access/users/{userId} 413", ["urn:grimoire:problem:payload-too-large"]),
        ("patch /app-api/admin/product-access/users/{userId} 503", ["urn:grimoire:problem:identity-unavailable"]),
    ];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
    [
        .. AppOpenApiAreaRules.SessionOnly(path, method, operation),
        .. AppOpenApiAreaRules.DeclaresAll(path, method, operation, ["401", "403", "503"]),
    ];
}
