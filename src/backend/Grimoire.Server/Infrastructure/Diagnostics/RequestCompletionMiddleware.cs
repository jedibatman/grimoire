using System.Diagnostics;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Routing;

namespace Grimoire.Server.Infrastructure.Diagnostics;

internal sealed class RequestCompletionMiddleware(
    RequestDelegate next,
    ILogger<RequestCompletionMiddleware> logger)
{
    private const string UnmatchedRoute = "unmatched";

    public async Task InvokeAsync(HttpContext context)
    {
        var started = Stopwatch.GetTimestamp();
        var matchedRoute = RouteTemplate(context);
        string? forcedOutcome = null;

        // One value for the log event and the X-Trace-Id header, so a public client can
        // quote the header and find the event. OnStarting survives the exception handler
        // clearing the response, so the header reaches every answer, a 500 included.
        var traceId = ProblemResults.TraceIdentifier(context);
        if (ProblemResults.CarriesTraceIdHeader(context.Request.Path))
        {
            context.Response.OnStarting(static state =>
            {
                var (httpContext, value) = ((HttpContext, string))state;
                httpContext.Response.Headers[ProblemResults.TraceIdHeader] = value;
                return Task.CompletedTask;
            }, (context, traceId));
        }

        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            forcedOutcome = "cancelled";
            throw;
        }
        catch
        {
            forcedOutcome = "server_error";
            throw;
        }
        finally
        {
            var outcome = context.RequestAborted.IsCancellationRequested
                ? "cancelled"
                : forcedOutcome ?? OutcomeForStatusCode(context.Response.StatusCode);
            matchedRoute = matchedRoute == UnmatchedRoute
                ? RouteTemplate(context)
                : matchedRoute;
            var elapsedMs = Math.Round(
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                3,
                MidpointRounding.AwayFromZero);
            var catalogState = DiagnosticContext.GetCatalogState(context);
            var collectionState = DiagnosticContext.GetCollectionState(context);

            if (outcome is "server_error" or "cancelled")
            {
                DiagnosticEvents.RequestFailed(
                    logger,
                    traceId,
                    matchedRoute,
                    outcome,
                    elapsedMs,
                    catalogState,
                    collectionState);
            }
            else
            {
                DiagnosticEvents.RequestCompleted(
                    logger,
                    traceId,
                    matchedRoute,
                    outcome,
                    elapsedMs,
                    catalogState,
                    collectionState);
            }
        }
    }

    private static string RouteTemplate(HttpContext context)
    {
        return (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? UnmatchedRoute;
    }

    private static string OutcomeForStatusCode(int statusCode)
    {
        return statusCode switch
        {
            >= StatusCodes.Status500InternalServerError => "server_error",
            >= StatusCodes.Status400BadRequest => "client_error",
            _ => "success"
        };
    }
}
