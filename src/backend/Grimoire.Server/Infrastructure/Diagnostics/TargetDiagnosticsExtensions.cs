using System.Text.Json;
using Grimoire.Server.Http;
using Microsoft.Extensions.Logging.Console;

namespace Grimoire.Server.Infrastructure.Diagnostics;

public static class TargetDiagnosticsExtensions
{
    /// <summary>
    /// The JSON console logger. With <paramref name="logsToStandardError"/>, every log line goes
    /// to stderr, so a command's own stdout output (the <c>catalog-sync</c> and <c>jobs</c>
    /// summaries) carries no log lines.
    /// </summary>
    public static ILoggingBuilder AddTargetJsonConsole(this ILoggingBuilder logging, bool logsToStandardError = false)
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
        if (logsToStandardError)
        {
            logging.Services.Configure<ConsoleLoggerOptions>(static options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        }

        logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Warning);
        logging.AddFilter("Microsoft.Extensions.Hosting.Internal.Host", LogLevel.None);
        logging.AddFilter(
            "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware",
            LogLevel.None);
        logging.AddFilter("Microsoft.AspNetCore.StaticFiles", LogLevel.None);
        logging.AddFilter(TargetDiagnosticEvents.IdentityCategory, LogLevel.Information);

        // Identity libraries log protocol material (tokens, claims, client requests) at
        // Debug and Information. Only warnings and errors reach the log, and
        // Microsoft.IdentityModel keeps PII display off (Program sets ShowPII false).
        logging.AddFilter("OpenIddict", LogLevel.Warning);
        logging.AddFilter("Microsoft.IdentityModel", LogLevel.Warning);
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
