namespace Grimoire.Server.Http;

internal static class TargetBoundaryFallbacks
{
    private const string NotFoundType =
        "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5";

    public static IEndpointRouteBuilder MapTargetBoundaryFallbacks(
        this IEndpointRouteBuilder endpoints)
    {
        endpoints
            .Map("/app-api/{**path}", static () =>
                TargetProblemResults.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Target API endpoint not found",
                    type: NotFoundType,
                    instance: ProblemDetailsInstances.TargetApi))
            .AllowAnonymous()
            .ExcludeFromDescription();

        // Upstream sign-in lives under /auth (design Decision 9). An unknown path, a GET
        // start, or any other method is a redacted 404, never the SPA shell. The handler
        // callbacks are answered inside authentication and never reach routing.
        endpoints
            .Map("/auth/{**path}", static () =>
                TargetProblemResults.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Sign-in endpoint not found",
                    type: NotFoundType,
                    instance: ProblemDetailsInstances.TargetApi))
            .AllowAnonymous()
            .ExcludeFromDescription();

        endpoints
            .Map("/health/{**path}", static () =>
                TargetProblemResults.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Health endpoint not found",
                    type: NotFoundType,
                    instance: ProblemDetailsInstances.Health))
            .AllowAnonymous()
            .ExcludeFromDescription();

        // The provider's protocol roots (design Decision 12). OpenIddict answers its own
        // endpoints inside authentication, and the pass-through endpoints are literal
        // routes, so only an unknown path or method lands here: a redacted 404, never
        // the SPA shell.
        foreach (var root in ProtocolRoots)
        {
            endpoints
                .Map(root + "/{**path}", static () =>
                    TargetProblemResults.Problem(
                        statusCode: StatusCodes.Status404NotFound,
                        title: "Protocol endpoint not found",
                        type: NotFoundType,
                        instance: ProblemDetailsInstances.TargetApi))
                .AllowAnonymous()
                .ExcludeFromDescription();
        }

        // Unknown public API paths answer as Phoenix did, in the public API's errors
        // envelope, for any method and with or without a token. A catch-all ranks below
        // literal routes, so a feature's /api/v1 operations always win.
        endpoints
            .Map("/api/v1/{**path}", static () => Results.Json(
                PublicApiNotFound,
                statusCode: StatusCodes.Status404NotFound))
            .AllowAnonymous()
            .ExcludeFromDescription();

        // Any other /api path (outside /api/v1, /api/health, /api/openapi, and /api/docs)
        // is a redacted Problem Details 404, never the SPA shell. /api/v1/{**path} and the
        // documentation routes have more literal segments, so they rank above this catch-all.
        endpoints
            .Map("/api/{**path}", static () =>
                TargetProblemResults.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "API endpoint not found",
                    type: NotFoundType,
                    instance: ProblemDetailsInstances.TargetApi))
            .AllowAnonymous()
            .ExcludeFromDescription();

        return endpoints;
    }

    private static readonly string[] ProtocolRoots = ["/oauth", "/openid", "/.well-known"];

    private static readonly Dictionary<string, Dictionary<string, string>> PublicApiNotFound = new(StringComparer.Ordinal)
    {
        ["errors"] = new(StringComparer.Ordinal) { ["detail"] = "Not Found" }
    };
}
