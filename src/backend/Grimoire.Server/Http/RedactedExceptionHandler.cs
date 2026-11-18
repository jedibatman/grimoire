using Grimoire.Server.Features.Accounts.Contracts;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Grimoire.Server.Http;

/// <summary>
/// Answers an unhandled exception with a fixed body and nothing from the exception: the
/// Phoenix <c>errors</c> envelope on <c>/api/v1/**</c> (design Decision 6), and the
/// Problem Details <c>500</c> with <c>traceId</c> on every other path. The request
/// completion event records the failure, and <c>/api/v1</c> responses carry the same
/// trace identifier in <see cref="TargetProblemResults.TraceIdHeader"/>.
/// </summary>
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

        if (TargetProblemResults.IsPublicApiPath(httpContext.Request.Path))
        {
            await PublicApiFailures.WriteInternalServerErrorAsync(httpContext);
            return true;
        }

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
