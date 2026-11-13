using System.Text.Json;
using Grimoire.Server.Http;

namespace Grimoire.Server.Infrastructure.Diagnostics;

public static class TargetDiagnosticsExtensions
{
    public static ILoggingBuilder AddTargetJsonConsole(this ILoggingBuilder logging)
    {
        ArgumentNullException.ThrowIfNull(logging);

        logging.ClearProviders();
        logging.AddJsonConsole(options =>
        {
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
            options.IncludeScopes = false;
            options.JsonWriterOptions = new JsonWriterOptions
            {
                Indented = false
            };
        });
        logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Warning);
        logging.AddFilter("Microsoft.Extensions.Hosting.Internal.Host", LogLevel.None);
        logging.AddFilter(
            "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware",
            LogLevel.None);
        logging.AddFilter("Microsoft.AspNetCore.StaticFiles", LogLevel.None);
        logging.AddFilter(
            "Grimoire.Server.Http.BootstrapPrincipalAuthenticationHandler",
            LogLevel.Warning);
        logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
        logging.AddFilter("Npgsql", LogLevel.None);

        return logging;
    }

    public static IServiceCollection AddTargetDiagnostics(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddExceptionHandler<RedactedExceptionHandler>();
        services.AddHostedService<TargetLifecycleLogger>();

        return services;
    }

    public static IApplicationBuilder UseTargetRequestDiagnostics(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.UseMiddleware<TargetRequestCompletionMiddleware>();
    }
}
