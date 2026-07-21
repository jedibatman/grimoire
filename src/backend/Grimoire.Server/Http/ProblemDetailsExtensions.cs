using System.Diagnostics;

namespace Grimoire.Server.Http;

public static class ProblemDetailsExtensions
{
    public static IServiceCollection AddTargetProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                context.ProblemDetails.Instance ??= ProblemDetailsInstances.GenericRequest;
                context.ProblemDetails.Extensions["traceId"] =
                    Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
                context.ProblemDetails.Extensions.Remove("exception");
                context.ProblemDetails.Extensions.Remove("stackTrace");
            };
        });

        return services;
    }
}
