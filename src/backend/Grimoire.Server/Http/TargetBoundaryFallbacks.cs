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

        return endpoints;
    }
}
