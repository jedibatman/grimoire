using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Grimoire.Server.Http;

public sealed class RedactedExceptionHandler : IExceptionHandler
{
    private const string InternalServerErrorType =
        "https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1";
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        _ = exception;

        var problemDetails = new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "An unexpected server error occurred.",
            Type = InternalServerErrorType,
            Instance = ProblemDetailsInstances.GenericRequest
        };
        // Never throws for an unacceptable Accept header (for example text/html), so the
        // handler never fails over to the developer exception page.
        await TargetProblemResults.WriteAsync(httpContext, problemDetails);

        return true;
    }
}
