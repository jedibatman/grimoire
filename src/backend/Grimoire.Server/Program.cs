using System.Text.Json.Serialization;
using Grimoire.Server.Configuration;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;

var runtimeMode = TargetRuntimeMode.Web;

try
{
    runtimeMode = TargetRuntimeModeParser.Parse(args);
    var builder = WebApplication.CreateBuilder(TargetRuntimeModeParser.HostArguments(args));

    builder.Logging.AddTargetJsonConsole();
    builder.Services.AddTargetConfiguration(builder.Configuration);
    builder.Services.AddTargetProblemDetails();
    builder.Services.AddTargetPersistence(builder.Configuration);
    builder.Services.AddTargetDiagnostics();

    // Strict number handling: target endpoints accept no JSON bodies, so this changes
    // no runtime behavior, and the generated OpenAPI integer schemas stop also
    // admitting numeric strings (the web default is AllowReadingFromString).
    builder.Services.ConfigureHttpJsonOptions(static options =>
        options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
    builder.Services.AddTargetAuthentication();
    builder.Services.AddTargetOpenApi();
    builder.Services.AddFeatureModules();

    await using var app = builder.Build();

    if (runtimeMode == TargetRuntimeMode.Migrate)
    {
        await app.Services
            .GetRequiredService<IPlatformMigrationRunner>()
            .RunAsync(CancellationToken.None);
        return;
    }

    if (runtimeMode == TargetRuntimeMode.InspectLegacy)
    {
        var inspection = await app.Services
            .GetRequiredService<ILegacyCatalogInspectionRunner>()
            .RunAsync(CancellationToken.None);

        if (!inspection.VerificationRecorded)
        {
            Environment.ExitCode = 2;
        }

        return;
    }

    app.UseTargetRequestDiagnostics();
    app.UseExceptionHandler();
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.UseAuthentication();
    app.UseAuthorization();

    // Target API and health routes map before the SPA fallback.
    app.MapTargetHealthEndpoints();
    app.MapFeatureModules();
    app.MapTargetBoundaryFallbacks();
    app.MapFallbackToFile("index.html");

    await app.RunAsync();
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    // Build-time OpenAPI generation stops the host after it is built by throwing
    // HostAbortedException; that exception must reach the generator untouched.
    TargetProcessFailureReporter.Write(runtimeMode, exception);
    Environment.ExitCode = 1;
}

public partial class Program;
