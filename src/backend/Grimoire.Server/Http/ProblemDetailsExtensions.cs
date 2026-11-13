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
                context.ProblemDetails.Extensions[TargetProblemResults.TraceIdMember] =
                    TargetProblemResults.TraceIdentifier(context.HttpContext);
                context.ProblemDetails.Extensions.Remove("exception");
                context.ProblemDetails.Extensions.Remove("stackTrace");
            };
        });

        return services;
    }
}
