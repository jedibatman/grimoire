namespace Grimoire.Server.Http;

internal static class TargetBoundaryFallbacks
{
    private const string NotFoundType =
        "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5";

    public static IEndpointRouteBuilder MapTargetBoundaryFallbacks(
        this IEndpointRouteBuilder endpoints)
    {
        endpoints
            .Map("/app-api/{**path}", static (HttpContext context) =>
                Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Target API endpoint not found",
                    type: NotFoundType,
                    instance: context.Request.Path))
            .ExcludeFromDescription();

        endpoints
            .Map("/health/{**path}", static (HttpContext context) =>
                Results.Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Health endpoint not found",
                    type: NotFoundType,
                    instance: context.Request.Path))
            .ExcludeFromDescription();

        return endpoints;
    }
}
