using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Grimoire.Server.Http;

/// <summary>
/// The single way target code writes RFC 9457 responses. The trace identifier is
/// stamped on the problem itself at execution time, so it survives both paths of
/// <see cref="Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult"/>: the Problem
/// Details service (which also applies <c>CustomizeProblemDetails</c>) and its plain
/// <c>application/problem+json</c> fallback used when no writer accepts the request,
/// for example <c>Accept: text/html</c>.
/// </summary>
internal static class TargetProblemResults
{
    public const string TraceIdMember = "traceId";

    /// <summary>
    /// The response header that carries the request's trace identifier on every
    /// <c>/api/v1/**</c> and <c>/api/health</c> response, where the body is the
    /// Phoenix-exact envelope and has no <c>traceId</c> member (design Decision 6).
    /// </summary>
    public const string TraceIdHeader = "X-Trace-Id";

    private static readonly PathString PublicApiPrefix = new("/api/v1");
    private static readonly PathString PublicHealthPath = new("/api/health");

    /// <summary>Whether <paramref name="path"/> is an <c>/api/v1/**</c> path, which answers with the <c>errors</c> envelope.</summary>
    public static bool IsPublicApiPath(PathString path)
    {
        return path.StartsWithSegments(PublicApiPrefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a response to <paramref name="path"/> carries <see cref="TraceIdHeader"/>.</summary>
    public static bool CarriesTraceIdHeader(PathString path)
    {
        return IsPublicApiPath(path) ||
               (path.StartsWithSegments(PublicHealthPath, StringComparison.OrdinalIgnoreCase, out var remaining) &&
                (!remaining.HasValue || remaining.Value == "/"));
    }

    public static IResult Problem(
        int statusCode,
        string title,
        string type,
        string instance,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Type = type,
            Instance = instance
        };
        foreach (var (name, value) in extensions ?? new Dictionary<string, object?>())
        {
            problemDetails.Extensions[name] = value;
        }

        return new TraceableProblemResult(problemDetails);
    }

    public static IResult ValidationProblem(
        IDictionary<string, string[]> errors,
        string title,
        string type,
        string instance)
    {
        return new TraceableProblemResult(new HttpValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = title,
            Type = type,
            Instance = instance
        });
    }

    public static Task WriteAsync(HttpContext httpContext, ProblemDetails problemDetails)
    {
        return new TraceableProblemResult(problemDetails).ExecuteAsync(httpContext);
    }

    public static string TraceIdentifier(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        return Activity.Current?.Id ?? httpContext.TraceIdentifier;
    }

    private sealed class TraceableProblemResult(ProblemDetails problemDetails) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            problemDetails.Extensions[TraceIdMember] = TraceIdentifier(httpContext);

            return TypedResults.Problem(problemDetails).ExecuteAsync(httpContext);
        }
    }
}
