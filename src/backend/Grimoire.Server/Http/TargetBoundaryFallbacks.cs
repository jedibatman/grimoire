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
